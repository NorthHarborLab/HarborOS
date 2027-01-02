import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import "./domain/notification-management-ui/style.css";
import App from "./App.vue";

async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "notification-channels",
      appName: "通知配置",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}
void mount();
