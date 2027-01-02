import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./host-ports/host-ports.css";

async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    let sudoElevated = false;
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "host-ports",
      appName: "MistyBerry Net",
      permissions: ["host.ports/read", "host.ports/preview", "host.ports/manage"],
      handlers: {
        "sudo.status": () => ({
          allowSudo: true,
          isSuperAdmin: true,
          elevated: sudoElevated,
          elevatedUntil: sudoElevated ? new Date(Date.now() + 600_000).toISOString() : null,
          remainingSeconds: sudoElevated ? 600 : 0,
          requireMfa: false,
          hostAgentConnected: true,
        }),
        "sudo.requestElevation": () => {
          sudoElevated = true;
          return {
            allowSudo: true,
            isSuperAdmin: true,
            elevated: true,
            elevatedUntil: new Date(Date.now() + 600_000).toISOString(),
            remainingSeconds: 600,
            requireMfa: false,
            hostAgentConnected: true,
          };
        },
        "sudo.revoke": () => {
          sudoElevated = false;
          return {
            allowSudo: true,
            isSuperAdmin: true,
            elevated: false,
            elevatedUntil: null,
            remainingSeconds: 0,
            requireMfa: false,
            hostAgentConnected: true,
          };
        },
        "hostPorts.list": () => ({
          hostAgentConnected: true,
          canPreview: true,
          canManage: true,
          allowSudo: true,
          sudoElevated,
          previewOrigin: "http://127.0.0.1:8082",
          summary: {
            total: 3,
            tcpCount: 2,
            udpCount: 1,
            publicCount: 1,
            loopbackCount: 2,
          },
          items: [
            {
              key: "tcp:ipv4:127.0.0.1:5173:pid:4120",
              protocol: "tcp",
              localAddress: "127.0.0.1",
              port: 5173,
              ipFamily: "ipv4",
              state: "LISTEN",
              exposure: "loopback",
              pid: 4120,
              processName: "vite",
              commandLine: "node ./node_modules/.bin/vite --port 5173",
              username: "hope",
              uid: 1000,
              workingDirectory: "/srv/workspace/demo-web",
              isProtected: false,
              isMistyBerryPort: false,
              canPreviewPort: true,
              canTerminate: true,
            },
            {
              key: "tcp:ipv4:0.0.0.0:8080:pid:1024",
              protocol: "tcp",
              localAddress: "0.0.0.0",
              port: 8080,
              ipFamily: "ipv4",
              state: "LISTEN",
              exposure: "public",
              pid: 1024,
              processName: "MistyBerry.Workbench",
              commandLine: "/opt/mistyberry/MistyBerry.Workbench",
              username: "mistyberry",
              uid: 998,
              workingDirectory: "/opt/mistyberry",
              isProtected: true,
              isMistyBerryPort: true,
              canPreviewPort: false,
              canTerminate: false,
            },
            {
              key: "udp:ipv4:127.0.0.53:53:pid:612",
              protocol: "udp",
              localAddress: "127.0.0.53",
              port: 53,
              ipFamily: "ipv4",
              state: "UNCONN",
              exposure: "loopback",
              pid: 612,
              processName: "systemd-resolved",
              commandLine: "/usr/lib/systemd/systemd-resolved",
              username: "systemd-resolve",
              uid: 101,
              workingDirectory: "/",
              isProtected: true,
              isMistyBerryPort: false,
              canPreviewPort: false,
              canTerminate: false,
            },
          ],
          total: 3,
        }),
        "hostPorts.createPreviewTicket": (raw) => {
          const params = (raw ?? {}) as { port?: number; input?: { path?: string | null } };
          const port = params.port ?? 5173;
          const targetPath = params.input?.path || "/";
          return {
            port,
            ticket: "preview-dev-ticket",
            bootstrapUrl: `http://127.0.0.1:${port}${targetPath}`,
            previewOrigin: "http://127.0.0.1:8082",
            targetPath,
            expiresAt: new Date(Date.now() + 60_000).toISOString(),
          };
        },
        "hostPorts.terminateProcess": (raw) => {
          const params = (raw ?? {}) as { pid?: number; input?: { force?: boolean } };
          return {
            pid: params.pid ?? 0,
            signal: params.input?.force ? "SIGKILL" : "SIGTERM",
            terminated: true,
          };
        },
      },
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}

void mount();
