# __APP_ID__

This project includes the exported Harbor.AppSdk NuGet package and desktop SDK tarball under the two vendor directories. It needs .NET 11 with Linux x64 Native AOT prerequisites, Node 22.12+ and pnpm 10.26.0. Use the installed harbor-cli or set HARBOR_CLI to the absolute path of scripts/dev/harbor-cli.sh.

## Local development

Run each command from the project root in its own terminal.

```bash
HARBOR_APP_SOCKET=/tmp/harbor-dev.sock dotnet run --project server
(cd web && pnpm install && pnpm dev)
"${HARBOR_CLI:-harbor-cli}" dev .
```

Opening http://127.0.0.1:5173 directly uses the SDK preview with a simulated status. In a desktop window the app calls /status through client.appBackend.request. Without HARBOR_DEV_COOKIE the CLI prints the request and exits. Set that variable to the authenticated Cookie header value for a kernel with dev sessions enabled. Ctrl+C unregisters the session. Match any custom --frontend-port and --backend-socket to the running processes.

The status widget shares the Vue entry point. Harbor File can send a show-path intent for .txt and .md files. The backend uses the kernel SDK for the installed version and a local status when launched without an instance token. To try the five SSE events or WebSocket echo locally, use a Unix socket client.

```bash
curl -N --unix-socket /tmp/harbor-dev.sock http://localhost/events
# WebSocket endpoint on the same Unix socket: /ws
```

## Signed package

Generate a key pair once in a private directory. Keep the private key outside source control.

```bash
(umask 077 && "${HARBOR_CLI:-harbor-cli}" keygen private.pem public.pem)
./build-hpkg.sh private.pem public.pem __APP_ID__.hpkg
```

The build checks TypeScript, bundles Vue, publishes the native server, signs the package and verifies it against the public key. Commit the generated dependency lock files for reproducible restores.
