import "@mistyberry/desktop-sdk/theme.css";
import { createApp } from "vue";
import App from "./App.vue";

if (import.meta.env.DEV && window.parent === window) {
  const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
  startDesktopPreview({
    enabled: import.meta.env.DEV,
    appId: "__APP_ID__",
    handlers: {
      "appBackend.request": () => ({ status: 200, headers: {}, bodyText: "__APP_ID__ (preview)" }),
    },
  });
}

createApp(App).mount("#app");
