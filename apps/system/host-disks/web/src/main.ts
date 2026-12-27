import "@harbor/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./disks.css";
async function start() {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@harbor/desktop-sdk/devtools");
    const params = new URLSearchParams(location.search);
    const { handlers } = await import("./preview");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "host-disks",
      appName: "Harbor Disks",
      permissions: ["host.disk/read"],
      handlers,
    });
    preview.context.theme = params.get("theme") === "light" ? "light" : "dark";
    preview.context.accentColor = "#0067C0";
    preview.context.locale = params.get("lang") === "en" ? "en-US" : "zh-CN";
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}
void start();
