#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Usage: forge-sandbox-verify.sh <candidate-dir-or-hpkg> [options]

Offline, network-denied (bwrap --unshare-net) verification for .hpkg candidates.
Publisher signing keys are always kept outside the sandbox.

Options:
  --mode <restricted-frontend|fullstack>  Verification mode (default: auto from manifest)
  --system-id <id>                       Check against reviewed system policy (auto only)
  --baseline <manifest.json>              Optional baseline manifest for capability diff
  --report <output.json>                  Optional path to write JSON report
  --help                                  Show this help message
EOF
}

if [[ $# -lt 1 ]]; then
  usage >&2
  exit 2
fi

candidate=""
mode="auto"
system_id=""
policy=""
baseline_manifest=""
report_path=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --system-id)
      [[ -n "$2" ]] || exit 2
      system_id="$2"
      shift 2
      ;;
    --mode)
      mode="${2:-}"
      shift 2
      ;;
    --baseline)
      baseline_manifest="${2:-}"
      shift 2
      ;;
    --report)
      report_path="${2:-}"
      shift 2
      ;;
    --help|-h)
      usage
      exit 0
      ;;
    -*)
      echo "Unknown option: $1" >&2
      usage >&2
      exit 2
      ;;
    *)
      if [[ -z "$candidate" ]]; then
        candidate="$1"
      else
        echo "Unexpected positional argument: $1" >&2
        exit 2
      fi
      shift
      ;;
  esac
done

if [[ "$mode" != "auto" && "$mode" != "restricted-frontend" && "$mode" != "fullstack" ]]; then
  echo "Invalid --mode: $mode" >&2
  exit 2
fi

if [[ ! -e "$candidate" ]]; then
  echo "Candidate not found: $candidate" >&2
  exit 2
fi

if [[ -n "$system_id" ]]; then
  [[ "$mode" == auto ]] || exit 2
  policy="$(cat "$(dirname "$0")/system-package-policy.json")"
fi
candidate_abs="$(realpath "$candidate")"
if [[ -n "$baseline_manifest" ]]; then
  if [[ ! -f "$baseline_manifest" ]]; then
    echo "Baseline manifest not found: $baseline_manifest" >&2
    exit 2
  fi
  baseline_manifest="$(realpath "$baseline_manifest")"
fi

if ! command -v bwrap >/dev/null 2>&1; then
  echo "bwrap is required for offline network-denied sandbox verification" >&2
  exit 2
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo "python3 is required for manifest and report verification" >&2
  exit 2
fi

work_dir="$(mktemp -d "${TMPDIR:-/tmp}/harbor-forge-verify.XXXXXX")"
trap 'rm -rf "$work_dir"' EXIT

target_dir="$candidate_abs"
if [[ -f "$candidate_abs" ]]; then
  mkdir -p "$work_dir/unpacked"
  python3 - "$candidate_abs" "$work_dir/unpacked" <<'PY'
import os, sys, zipfile

archive_path, out_dir = sys.argv[1], sys.argv[2]
real_out = os.path.realpath(out_dir)

with zipfile.ZipFile(archive_path, "r") as zf:
    for info in zf.infolist():
        name = info.filename
        if name.startswith("/") or ".." in name.split("/") or "\x00" in name:
            raise SystemExit(f"Unsafe archive entry path: {name}")
        mode = (info.external_attr >> 16) & 0o170000
        if mode == 0o120000:
            raise SystemExit(f"Symlink entry forbidden in candidate archive: {name}")
        dest = os.path.realpath(os.path.join(real_out, name))
        if dest != real_out and not dest.startswith(real_out + os.sep):
            raise SystemExit(f"Archive path escapes extraction root: {name}")
        zf.extract(info, real_out)
PY
  target_dir="$work_dir/unpacked"
fi

# Build sandbox arguments with an explicit allowlist of runtime directories (no full / bind)
# so publisher signing keys anywhere on the host are physically unreachable inside the sandbox.
bwrap_args=(
  --unshare-net
  --unshare-pid
  --die-with-parent
  --tmpfs /
  --proc /proc
  --dev /dev
  --tmpfs /tmp
  --bind "$work_dir" "$work_dir"
  --ro-bind "$target_dir" "$target_dir"
  --clearenv
  --setenv PATH "${PATH:-/usr/local/bin:/usr/bin:/bin}"
  --setenv HOME "/nonexistent"
  --setenv DOTNET_CLI_TELEMETRY_OPTOUT "1"
  --setenv NUGET_NET_TIMEOUT "1"
)

# Mount only minimal OS runtime directories read-only.
for sys_path in /usr /bin /sbin /lib /lib64 /lib32 /etc/alternatives /etc/ld.so.cache /etc/ld.so.conf /etc/ld.so.conf.d /etc/ssl; do
  if [[ -e "$sys_path" ]]; then
    if [[ -L "$sys_path" ]]; then
      link_target="$(readlink "$sys_path")"
      bwrap_args+=(--symlink "$link_target" "$sys_path")
    else
      bwrap_args+=(--ro-bind "$sys_path" "$sys_path")
    fi
  fi
done

if [[ -n "$baseline_manifest" ]]; then
  bwrap_args+=(--ro-bind "$baseline_manifest" "$baseline_manifest")
fi

# Ensure a writable scratch path for the sandbox report.
sandbox_report="$work_dir/report.json"

cat > "$work_dir/verify_inner.py" <<'PY'
import datetime
import json
import os
import re
import sys

target_dir = sys.argv[1]
requested_mode = sys.argv[2]
baseline_path = sys.argv[3] if len(sys.argv) > 3 and sys.argv[3] else None
report_out = sys.argv[4]
system_id = sys.argv[5]

FORBIDDEN_CODE_PATTERNS = [
    ("ef_core", re.compile(r"\bMicrosoft\.EntityFrameworkCore\b")),
    ("mvc_controller", re.compile(r"\bControllerBase\b")),
    ("quartz", re.compile(r"""\bQuartz(?:\.\w+|/\d)|\busing\s+Quartz\s*;|(?:Include|Update)\s*=\s*["']Quartz["']|["']Quartz["']\s*:""", re.I)),
    ("kernel_source_ref", re.compile(r"<ProjectReference[^>]+kernel[\\/]")),
    ("shell_source_ref", re.compile(r"<ProjectReference[^>]+web[\\/]apps[\\/]shell")),
]

PRIVILEGED_CAPABILITIES = {
    "host.exec",
    "host.docker",
    "host.firewall",
    "host.apt",
    "host.disk",
    "host.network",
    "host.systemd",
    "secrets.write",
    "sudo.exec",
    "sudo.elevate",
}

def is_privileged(cap: str) -> bool:
    return cap in PRIVILEGED_CAPABILITIES or cap.startswith("host.") or cap.startswith("sudo.")

checks = []
def add_check(name: str, passed: bool, detail: str):
    checks.append({"name": name, "passed": bool(passed), "detail": detail})

# 1. Locate and validate manifest.json
manifest_path = os.path.join(target_dir, "manifest.json")
manifest = None
if os.path.isfile(manifest_path):
    try:
        with open(manifest_path, "r", encoding="utf-8") as fh:
            manifest = json.load(fh)
        add_check("manifest_valid", True, "manifest.json parsed cleanly")
    except Exception as ex:
        add_check("manifest_valid", False, f"Invalid manifest.json: {ex}")
else:
    add_check("manifest_valid", False, "manifest.json missing")

# 候选包不能自行选择权限基线, 必须由受信调用方指定预期 ID
if system_id:
    expected = json.loads(sys.argv[6]).get(system_id)
    approved = isinstance(manifest, dict) and manifest.get("id") == system_id and bool(expected)
    # 打包器会显式序列化 HarborAppBackendSpec 的默认值, 仅补齐省略字段
    def policy_fields(document):
        values = {k: document.get(k) for k in expected}
        values["headless"] = document.get("headless", False)
        backend = values.get("backend")
        if isinstance(backend, dict):
            values["backend"] = {
                "idleTimeoutSeconds": 300, "lifecycle": "on-demand", "headless": False,
                **backend,
            }
        return json.dumps(values, sort_keys=True)
    approved = approved and policy_fields(manifest) == policy_fields(expected)
    add_check("system_policy", approved, f"System package policy: {system_id}")

if isinstance(manifest, dict):
    backend = manifest.get("backend")
    headless = manifest.get("headless") is True or (
        isinstance(backend, dict) and backend.get("headless") is True)
    if backend is not None or headless:
        entry = backend.get("entrypoint") if isinstance(backend, dict) else None
        path = os.path.join(target_dir, "server", "linux-x64", entry) if isinstance(entry, str) else ""
        valid = bool(path and entry and os.path.basename(entry) == entry and os.path.isfile(path)
                     and not os.path.islink(path) and os.path.getsize(path) > 0)
        add_check("backend_entry", valid, "Check declared linux-x64 backend")
    web = manifest.get("webEntry")
    if not headless or web:
        valid = bool(isinstance(web, str) and web and not web.startswith("/") and ".." not in web.split("/")
                     and os.path.isfile(os.path.join(target_dir, "web", web)))
        add_check("web_entry", valid, "Check declared web entry")

# Resolve effective mode
effective_mode = requested_mode
if effective_mode == "auto":
    if system_id:
        effective_mode = "system"
    elif isinstance(manifest, dict) and manifest.get("backend") is None:
        effective_mode = "restricted-frontend"
    else:
        effective_mode = "fullstack"

# 2. Boundary checks: symlinks, private keys, forbidden source references
symlinks = []
embedded_keys = []
boundary_hits = []
csproj_files = []
lock_files = []
source_exts = {".cs", ".csproj", ".fs", ".ts", ".js", ".vue", ".mjs", ".json"}

for root, dirs, files in os.walk(target_dir, followlinks=False):
    for dname in list(dirs):
        full = os.path.join(root, dname)
        if os.path.islink(full):
            symlinks.append(os.path.relpath(full, target_dir))
            dirs.remove(dname)
    for fname in files:
        full = os.path.join(root, fname)
        rel = os.path.relpath(full, target_dir)
        if os.path.islink(full):
            symlinks.append(rel)
            continue
        lower = fname.lower()
        if lower.endswith(".pem") or lower.endswith(".key") or lower.endswith(".pfx") or lower.endswith(".p12"):
            embedded_keys.append(rel)
        if lower.endswith(".csproj"):
            csproj_files.append(rel)
        if fname in ("packages.lock.json", "pnpm-lock.yaml", "package-lock.json"):
            lock_files.append(rel)
        _, ext = os.path.splitext(lower)
        if ext in source_exts:
            try:
                with open(full, "r", encoding="utf-8", errors="ignore") as fh:
                    text = fh.read()
                for rule_name, rx in FORBIDDEN_CODE_PATTERNS:
                    if rx.search(text):
                        boundary_hits.append(f"{rel}:{rule_name}")
            except OSError as ex:
                boundary_hits.append(f"{rel}:read_error({ex})")

add_check(
    "boundary_no_symlinks",
    len(symlinks) == 0,
    "No symlinks found" if not symlinks else f"Forbidden symlinks: {', '.join(symlinks[:10])}",
)
add_check(
    "boundary_no_signing_keys",
    len(embedded_keys) == 0,
    "No private key material found in candidate" if not embedded_keys else f"Forbidden key files: {', '.join(embedded_keys[:10])}",
)
add_check(
    "boundary_source_isolation",
    len(boundary_hits) == 0,
    "No forbidden references or non-AOT patterns detected" if not boundary_hits else f"Violations: {', '.join(boundary_hits[:10])}",
)

# 3. Offline locked build check
lock_ok = True
lock_detail = "No source project files requiring lockfile verification"
if csproj_files:
    has_nuget_lock = any(os.path.basename(p) == "packages.lock.json" for p in lock_files)
    lock_ok = has_nuget_lock
    lock_detail = (
        f"Found packages.lock.json alongside {len(csproj_files)} .csproj file(s)"
        if has_nuget_lock
        else f"Missing packages.lock.json for {len(csproj_files)} .csproj file(s)"
    )
elif lock_files:
    lock_detail = f"Lockfile(s) present: {', '.join(sorted(lock_files))}"

add_check("locked_build_integrity", lock_ok, lock_detail)

# 4. Capability manifest diff check
added_caps = []
removed_caps = []
rejected_caps = []
apt_violations = []

if isinstance(manifest, dict):
    caps = sorted({str(c) for c in (manifest.get("capabilities") or [])})
    apt_deps = manifest.get("aptDependencies") or []
    backend = manifest.get("backend")

    if baseline_path:
        with open(baseline_path, "r", encoding="utf-8") as fh:
            baseline = json.load(fh)
        base_caps = sorted({str(c) for c in (baseline.get("capabilities") or [])})
        added_caps = sorted(set(caps) - set(base_caps))
        removed_caps = sorted(set(base_caps) - set(caps))
    else:
        added_caps = caps

    if effective_mode == "restricted-frontend":
        rejected_caps = sorted(c for c in caps if is_privileged(c))
        if apt_deps:
            apt_violations = [
                str(d.get("package", d) if isinstance(d, dict) else d) for d in apt_deps
            ]
        backend_ok = backend is None
        cap_ok = len(rejected_caps) == 0 and len(apt_violations) == 0 and backend_ok
        details = []
        if rejected_caps:
            details.append(f"privileged capabilities rejected: {', '.join(rejected_caps)}")
        if apt_violations:
            details.append(f"APT dependencies rejected in restricted-frontend mode: {', '.join(apt_violations)}")
        if not backend_ok:
            details.append("backend entrypoint rejected in restricted-frontend mode")
        add_check(
            "capability_manifest_diff",
            cap_ok,
            "Restricted frontend capability check passed" if cap_ok else "; ".join(details),
        )
    else:
        add_check(
            "capability_manifest_diff",
            True,
            f"{effective_mode} capability diff recorded (+{len(added_caps)} / -{len(removed_caps)})",
        )
else:
    add_check("capability_manifest_diff", False, "Cannot evaluate capabilities without valid manifest.json")

# 5. Verify publisher signing env vars are absent inside sandbox
signing_env_leaked = [k for k in os.environ if "SIGNING" in k.upper() or "PRIVATE_KEY" in k.upper()]
add_check(
    "signing_key_env_isolated",
    len(signing_env_leaked) == 0,
    "No signing key environment variables exposed to sandbox"
    if not signing_env_leaked
    else f"Leaked env vars: {', '.join(signing_env_leaked)}",
)

overall_passed = all(c["passed"] for c in checks)
report = {
    "schemaVersion": 1,
    "timestamp": datetime.datetime.now(datetime.timezone.utc).isoformat().replace("+00:00", "Z"),
    "candidate": os.path.basename(target_dir),
    "mode": effective_mode,
    "sandbox": {
        "engine": "bwrap",
        "networkDenied": True,
        "signingKeysIsolated": len(signing_env_leaked) == 0,
    },
    "capabilityDiff": {
        "added": added_caps,
        "removed": removed_caps,
        "rejected": rejected_caps,
        "rejectedAptDependencies": apt_violations,
    },
    "checks": checks,
    "passed": overall_passed,
}

with open(report_out, "w", encoding="utf-8") as fh:
    json.dump(report, fh, ensure_ascii=False, indent=2)
    fh.write("\n")

sys.exit(0 if overall_passed else 1)
PY

set +e
bwrap "${bwrap_args[@]}" -- python3 "$work_dir/verify_inner.py" "$target_dir" "$mode" "$baseline_manifest" "$sandbox_report" "$system_id" "$policy"
status=$?
set -e

if [[ -f "$sandbox_report" ]]; then
  if [[ -n "$report_path" ]]; then
    mkdir -p "$(dirname "$report_path")"
    cp "$sandbox_report" "$report_path"
  fi
  cat "$sandbox_report"
fi

exit "$status"
