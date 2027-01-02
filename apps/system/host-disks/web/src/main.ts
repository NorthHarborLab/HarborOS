import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./disks.css";
async function start() {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const params = new URLSearchParams(location.search);
    const { handlers } = await import("./preview");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "host-disks",
      appName: "MistyBerry Disks",
      permissions: ["host.disk/read"],
      handlers,
    });
    preview.context.theme = params.get("theme") === "light" ? "light" : "dark";
    preview.context.locale = params.get("lang") === "en" ? "en-US" : "zh-CN";
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}
void start();
