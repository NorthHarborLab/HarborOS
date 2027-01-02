import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./host-ladder/host-ladder.css";

async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      ...(await import("./preview")).previewData(),
      enabled: import.meta.env.DEV,
      appId: "host-ladder",
      appName: "MistyBerry Ladder",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}

void mount();
