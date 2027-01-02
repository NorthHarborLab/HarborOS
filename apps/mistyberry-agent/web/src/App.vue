<script setup lang="ts">
import { onBeforeUnmount, ref, shallowRef } from "vue";
import { useAppFeedback, type DesktopDevSession } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { routeOf, routeName } from "./dev-workbench/helpers/engineRoutes";
import { agentClient as client } from "./agentBackendClient";
import { isAgentEnglish, setAgentLocale, tAgent } from "./dev-workbench/agentLocale";
import DevWorkbenchApp from "./dev-workbench/DevWorkbenchApp.vue";

const mode = ref<"window" | "widget">();
const sessions = shallowRef<DesktopDevSession[]>([]);
const error = ref(false);
const initialized = ref(false);
const refreshing = ref(false);
let disposed = false;
const feedback = useAppFeedback(client);
const english = isAgentEnglish;
let stopTheme: (() => void) | undefined;
let stopInvalidation: (() => void) | undefined;
let stopVisibility: (() => void) | undefined;
let onDocumentVisibility: (() => void) | undefined;

function locale(value?: string) {
  setAgentLocale(value);
}
const stopLocale = client.on("locale-changed", (value) => {
  if (value && typeof value === "object" && "locale" in value) locale(String(value.locale));
});
async function refresh() {
  if (refreshing.value || disposed) return;
  refreshing.value = true;
  try {
    sessions.value = (await client.devWorkbench.sessions("")).slice(0, 6);
    initialized.value = true;
    error.value = false;
  } catch (reason) {
    if (disposed) return;
    const status = (reason as { status?: number } | null)?.status;
    if (status === 401 || status === 403) sessions.value = [];
    if (!error.value) {
      void feedback.notifyError(
        reason,
        tAgent("无法读取最近会话", "Could not load recent sessions"),
      );
    }
    error.value = true;
  } finally {
    refreshing.value = false;
  }
}
void client
  .ready()
  .then((context) => {
    if (disposed) return;
    locale(context.locale);
    if (context.widget || context.mode === "widget" || context.mode === "widget-popover") {
      mode.value = "widget";
      const theme = bindModuleTheme(client);
      theme.initialize(context);
      stopTheme = theme.stop;
      stopInvalidation = client.on("data-invalidated", (rawEvent) => {
        const resource = Reflect.get(Object(rawEvent), "resource");
        if (
          typeof resource === "string" &&
          resource.startsWith("app.mistyberry-agent") &&
          !document.hidden
        ) {
          void refresh();
        }
      });
      stopVisibility = client.widgets.onVisibilityChange((visible) => {
        if (visible && !document.hidden) {
          void refresh();
        }
      });
      onDocumentVisibility = () => {
        if (!document.hidden) {
          void refresh();
        }
      };
      document.addEventListener("visibilitychange", onDocumentVisibility);
      void refresh();
    } else {
      mode.value = "window";
    }
  })
  .catch(() => {
    mode.value = "window";
  });
onBeforeUnmount(() => {
  disposed = true;
  stopInvalidation?.();
  stopVisibility?.();
  if (onDocumentVisibility) {
    document.removeEventListener("visibilitychange", onDocumentVisibility);
    onDocumentVisibility = undefined;
  }
  stopTheme?.();
  stopLocale();
});
</script>

<template>
  <DevWorkbenchApp v-if="mode === 'window'" />
  <section v-else-if="mode === 'widget'" class="agent-widget">
    <header>
      <strong>MistyBerry Agent</strong>
      <button @click="client.widgets.openApp({ commandId: 'new-session' })">
        {{ english ? "+ New session" : "+ 新建会话" }}
      </button>
    </header>
    <button v-if="error" :disabled="refreshing" @click="refresh">
      {{
        sessions.length
          ? tAgent("更新失败，显示上次结果 · 重试", "Showing previous sessions · Retry")
          : tAgent("读取失败 · 重试", "Load failed · Retry")
      }}
    </button>
    <p v-else-if="!initialized" role="status">
      {{ tAgent("正在读取最近会话…", "Loading recent sessions…") }}
    </p>
    <p v-else-if="!sessions.length">{{ english ? "No recent sessions" : "暂无最近会话" }}</p>
    <button
      v-for="item in sessions"
      :key="item.id"
      @click="
        client.widgets.openApp({
          projectId: item.projectId,
          workspaceId: item.workspaceId,
          sessionId: item.id,
        })
      "
    >
      <span>{{ item.title }}</span
      ><small>{{ routeName(routeOf(item)) }} · {{ item.status }}</small>
    </button>
  </section>
</template>

<style scoped>
.agent-widget {
  padding: 10px;
  height: 100%;
  overflow: auto;
}
header,
button {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
}
button {
  color: inherit;
  border: 0;
  background: transparent;
  border-radius: 6px;
  cursor: pointer;
  padding: 7px;
}
button:hover {
  background: color-mix(in srgb, currentColor 8%, transparent);
}
section > button {
  width: 100%;
}
span {
  text-overflow: ellipsis;
  white-space: nowrap;
  overflow: hidden;
}
small {
  white-space: nowrap;
  opacity: 0.8;
}
</style>
