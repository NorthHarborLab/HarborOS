import "./harbor-info/style.css";
import "@harbor/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./harbor-info/HarborInfoApp.vue";
async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@harbor/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "harbor-info",
      appName: "Harbor Info",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}
void mount();
