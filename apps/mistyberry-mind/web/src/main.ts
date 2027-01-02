import "@mistyberry/desktop-sdk/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./mind.css";

async function bootstrap(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const [{ startDesktopPreview }, { createMindPreviewBackend }] = await Promise.all([
      import("@mistyberry/desktop-sdk/devtools"),
      import("./previewMock"),
    ]);
    const paramsUrl = new URLSearchParams(window.location.search);
    const initialTheme = paramsUrl.get("theme") === "dark" ? "dark" : "light";
    const initialLocale = paramsUrl.get("locale") === "en-US" ? "en-US" : "zh-CN";
    const initialMode = paramsUrl.get("mode") === "widget" ? "widget" : "window";
    const mock = createMindPreviewBackend();
    document.body.classList.add("mind-preview");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      toolbarCollapsed: true,
      appId: "mistyberry-mind",
      appName: "MistyBerry Mind",
      theme: initialTheme,
      locale: initialLocale,
      mode: initialMode,
      handlers: mock.handlers,
    });
    import.meta.hot?.dispose(() => {
      preview.dispose();
      document.body.classList.remove("mind-preview");
    });
  }
  createApp(App).mount("#app");
}

void bootstrap();
