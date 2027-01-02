#!/usr/bin/env bash
# 由 offline-install.sh 在独立的网络、进程和临时文件系统中执行
set -euo pipefail
test "$PWD" = /tmp
test "$MISTYBERRY_OFFLINE_STAGE" = /factory
test "$(ip -o link | wc -l)" = 1
umask 077
mkdir -p native/system packages
publisher=/tmp/native/system/local-publisher
/packager keygen "$publisher-private.pem" "$publisher-public.pem"
while read -r id version dependencies; do
  /packager pack "/factory/$id" "packages/$id.mbpkg" "$publisher-private.pem" "$publisher-public.pem"
done </records/dependencies.log
sha256sum packages/*.mbpkg > /records/native-packages.sha256
export MistyBerry__DataDirectory=/tmp/native MistyBerry__SystemPackagesDirectory=/tmp/packages
export MistyBerry__WebRootDirectory=/kernel/wwwroot MistyBerry__BindAddress=127.0.0.1
export MistyBerry__ShellPort=18081 MistyBerry__PackagePort=18082 MistyBerry__DevPreviewPort=18083
core=/tmp/native/system/os_core.db
origin=http://127.0.0.1:18081
kernel_request() {
  local route=$1
  shift
  curl --fail-with-body -sS -c /tmp/session -b /tmp/session -H "Origin: $origin" \
    -H "X-MistyBerry-Shell: 1" -H "Content-Type: application/json" "$origin/api/$route" "$@"
}
install_probe() {
  local version=$1 allow_downgrade=${2:-false}
  jq --arg value "$version" '.version=$value' /probe/manifest.json > probe/manifest.json
  /packager pack probe "probe-$version.mbpkg" "$publisher-private.pem" "$publisher-public.pem"
  {
    printf '{"fileName":"photo-probe-%s.mbpkg","contentBase64":"' "$version"
    base64 -w0 "probe-$version.mbpkg"
    printf '","grantedCapabilities":[],"allowDowngrade":%s}' "$allow_downgrade"
  } > install.json
  kernel_request system/apps/install --data-binary @install.json > /tmp/receipt
  test "$(sqlite3 -readonly "$core" "SELECT active_version FROM installed_apps WHERE app_id='photo-probe';")" = "$version"
}
wait_probe() {
  for attempt in {1..80}; do
    if pgrep -x photo-probe-ser >/dev/null; then return 0; fi
    sleep 0.25
  done
  tail -30 "$log"
  return 1
}

if [[ -d /probe ]]; then
  jq -e '.id=="photo-probe" and .backend.headless and .backend.lifecycle=="daemon"' /probe/manifest.json >/dev/null
  cp -R /probe probe
  password="$(head -c24 /dev/urandom | base64)"
  printf '{"username":"testadmin","displayName":"Test","password":"%s"}' "$password" > bootstrap.json
  printf '{"password":"%s"}' "$password" > sudo.json
fi
for boot in 1 2; do
  log="/records/native-$boot.log"
  /kernel/mistyberry-kernel >"$log" 2>&1 &
  pid=$!
  ready=false
  for attempt in {1..180}; do
    if ! kill -0 "$pid" 2>/dev/null; then tail -30 "$log"; exit 1; fi
    if curl -fs --max-time 1 http://127.0.0.1:18081/health/ready > /tmp/health; then
      ready=true
      break
    fi
    sleep 0.25
  done
  "$ready" || { tail -30 "$log"; exit 1; }
  grep -q '"status":"ok"' /tmp/health
  curl -fs http://127.0.0.1:18081/ > /tmp/shell
  grep -qi '<!doctype html>' /tmp/shell
  ps -eo pid,ppid,comm >"/records/processes-$boot.log"
  sqlite3 -readonly "$core" "SELECT app_id || ' ' || active_version FROM installed_apps WHERE enabled=1 AND is_system=1 AND active_version=factory_version ORDER BY app_id;" > "/records/installed-$boot.log"
  diff -u <(cut -d' ' -f1,2 /records/dependencies.log | LC_ALL=C sort) "/records/installed-$boot.log"
  if [[ -d /probe ]]; then
    if [[ "$boot" == 1 ]]; then
      kernel_request auth/bootstrap --data-binary @bootstrap.json > /dev/null
      kernel_request auth/sudo --data-binary @sudo.json > /dev/null
      install_probe 1.0.0
      wait_probe
      kernel_request desktop/catalog | jq -e 'all(.items[]; .id!="photo-probe")' >/dev/null
    else
      wait_probe
      kernel_request auth/sudo --data-binary @sudo.json > /dev/null
      install_probe 1.1.0
      wait_probe
      install_probe 1.0.0 true
      wait_probe
      kernel_request system/apps/photo-probe -X PUT -d '{"enabled":false,"grantedCapabilities":[]}' >/dev/null
      if pgrep -x photo-probe-ser >/dev/null; then exit 1; fi
      kernel_request system/apps/photo-probe -X DELETE >/dev/null
      echo "无窗口原生探针重启、升级、回退、禁用与卸载通过"
    fi
  fi
  if [[ "$boot" == 2 || ! -d /probe ]]; then
    test "$(sqlite3 -readonly "$core" "SELECT count(*) FROM installed_apps;")" = 24
  fi
  test -z "$(find /tmp/native -name photos.db -print -quit)"
  kill -TERM "$pid"
  wait "$pid"
  echo "原生内核第 $boot 次启动通过，24 个默认包已就绪"
done
