# __APP_ID__

This fullstack `.mbpkg` project consumes the versioned `MistyBerry.AppSdk` NuGet package in `server/vendor/` and `@mistyberry/desktop-sdk` tarball in `web/vendor/`. It requires .NET 11 with Linux x64 Native AOT prerequisites, Node 22.12+, and pnpm 10.26.0.

## Initial Lockfiles

Generate and commit deterministic lockfiles once before running locked builds:

```bash
dotnet restore server/Server.csproj -r linux-x64
(cd web && pnpm install)
"${MISTYBERRY_CLI:-mistyberry-packager}" check .
```

## Local Development

Run the backend either on a Unix domain socket (for `mistyberry-packager dev .` with a running MistyBerry kernel) or on a strict loopback HTTP port for standalone debugging:

```bash
# Option A: Kernel-bridged UDS development
MISTYBERRY_APP_SOCKET=/tmp/mistyberry-dev.sock dotnet run --project server
(cd web && pnpm dev)
"${MISTYBERRY_CLI:-mistyberry-packager}" dev .

# Option B: Standalone loopback HTTP debugging (127.0.0.1 / localhost only)
MISTYBERRY_DEV_LISTEN_HTTP=http://127.0.0.1:5080 dotnet run --project server
```

Opening `http://127.0.0.1:5173` directly activates `startDesktopPreview` with floating theme/locale/mode controls.

## Two-Step Staged Build & Signing

Keep publisher private keys outside the build environment and out of source control.

1. **Build unsigned candidate into `stage/`** (no private key accepted):

```bash
./build-mbpkg.sh
"${MISTYBERRY_CLI:-mistyberry-packager}" check stage
```

2. **Sign and verify in a trusted signing environment**:

```bash
(umask 077 && "${MISTYBERRY_CLI:-mistyberry-packager}" keygen private.pem public.pem)
"${MISTYBERRY_CLI:-mistyberry-packager}" pack stage __APP_ID__.mbpkg private.pem public.pem
"${MISTYBERRY_CLI:-mistyberry-packager}" verify __APP_ID__.mbpkg public.pem
```
