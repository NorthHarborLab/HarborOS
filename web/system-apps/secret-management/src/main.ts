import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import "./style.css";

async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: true,
      appId: "secret-management",
      appName: "身份与授权中心",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  const { default: App } = await import("./App.vue");
  createApp(App).mount("#app");
}
void mount();
