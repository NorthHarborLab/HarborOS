import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import "./domain/audit-ui/style.css";
import App from "./App.vue";

async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "system-audit",
      appName: "系统审计",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}
void mount();
