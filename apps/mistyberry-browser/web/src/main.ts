import "@mistyberry/desktop-sdk/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./browser.css";
import "./menuBar.css";

async function bootstrap(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const [{ startDesktopPreview }, { createBrowserPreviewHandlers }] = await Promise.all([
      import("@mistyberry/desktop-sdk/devtools"),
      import("./preview"),
    ]);
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "mistyberry-browser",
      appName: "MistyBerry Browser",
      handlers: createBrowserPreviewHandlers(),
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}

void bootstrap();
