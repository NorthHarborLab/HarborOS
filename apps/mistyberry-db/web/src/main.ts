import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./db-studio/db-studio.css";

async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "mistyberry-db",
      appName: "MistyBerry DB",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}

void mount();
