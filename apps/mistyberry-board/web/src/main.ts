import "@mistyberry/desktop-sdk/theme.css";
import { DESKTOP_CHANNEL } from "@mistyberry/desktop-sdk";
import { createApp } from "vue";
import App from "./App.vue";
import "./board.css";

async function bootstrap(): Promise<void> {
  let postMountHook: (() => void) | undefined;
  if (import.meta.env.DEV && window.parent === window) {
    const [{ startDesktopPreview }, { createBoardPreviewBackend }] = await Promise.all([
      import("@mistyberry/desktop-sdk/devtools"),
      import("./previewMock"),
    ]);
    const paramsUrl = new URLSearchParams(window.location.search);
    const initialTheme = paramsUrl.get("theme") === "dark" ? "dark" : "light";
    const initialLocale = paramsUrl.get("locale") === "en-US" ? "en-US" : "zh-CN";
    const initialMode = paramsUrl.get("mode") === "widget" ? "widget" : "window";
    const toolbarCollapsed = paramsUrl.get("toolbar") === "collapsed";

    const mock = createBoardPreviewBackend({
      onOpenWindowFromWidget: (openParams) => {
        const nextUrl = new URL(window.location.href);
        nextUrl.searchParams.set("mode", "window");
        if (typeof openParams.intent === "string") {
          nextUrl.searchParams.set("intent", openParams.intent);
        }
        if (typeof openParams.workspaceId === "string") {
          nextUrl.searchParams.set("workspaceId", openParams.workspaceId);
        }
        if (typeof openParams.taskId === "string") {
          nextUrl.searchParams.set("taskId", openParams.taskId);
        }
        nextUrl.hash = "";
        window.location.assign(nextUrl.toString());
      },
    });
    const removeSseShim = mock.installSseFetchShim();
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "mistyberry-board",
      appName: "MistyBerry Board",
      theme: initialTheme,
      locale: initialLocale,
      mode: initialMode,
      toolbarCollapsed,
      handlers: mock.handlers,
    });

    const urlIntent = paramsUrl.get("intent");
    const urlWorkspaceId = paramsUrl.get("workspaceId");
    const urlTaskId = paramsUrl.get("taskId");
    if (urlIntent && (urlWorkspaceId || urlTaskId)) {
      postMountHook = () => {
        window.setTimeout(() => {
          window.postMessage(
            {
              channel: DESKTOP_CHANNEL,
              kind: "event",
              instanceId: preview.context.instanceId,
              sessionId: preview.context.sessionId,
              generation: preview.context.generation,
              event: "intent-received",
              payload: {
                appId: "mistyberry-board",
                intent: urlIntent,
                payload: {
                  ...(urlWorkspaceId ? { workspaceId: urlWorkspaceId } : {}),
                  ...(urlTaskId ? { taskId: urlTaskId } : {}),
                },
              },
            },
            window.location.origin,
          );
        }, 60);
      };
    }

    import.meta.hot?.dispose(() => {
      removeSseShim();
      preview.dispose();
    });
  }
  createApp(App).mount("#app");
  postMountHook?.();
}

void bootstrap();
