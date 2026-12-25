import "@harbor/desktop-sdk/ui/theme.css";
import "@harbor/desktop-sdk/ui/grid/vxe-grid.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./style.css";
import "./profile-layout.css";
async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@harbor/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "personal-center",
      appName: "个人中心",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}
void mount();
