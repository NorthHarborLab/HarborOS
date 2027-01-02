# __APP_ID__

This pure-frontend `.mbpkg` project (`backend: null`) consumes the versioned `@mistyberry/desktop-sdk` tarball in `web/vendor/`. It requires Node 22.12+ and pnpm 10.26.0.

## Initial Lockfile & Local Preview

```bash
(cd web && pnpm install)
"${MISTYBERRY_CLI:-mistyberry-packager}" check .
(cd web && pnpm dev)
```

Opening `http://127.0.0.1:5173` directly runs `startDesktopPreview` with interactive theme, accent, locale, and widget/window switching.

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
