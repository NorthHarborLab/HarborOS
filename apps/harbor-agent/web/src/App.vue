<script setup lang="ts">
import { onBeforeUnmount, ref, shallowRef } from "vue";
import { useAppFeedback, type DesktopDevSession } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { agentClient as client } from "./agentBackendClient";
import { isAgentEnglish, setAgentLocale, tAgent } from "./dev-workbench/agentLocale";
import DevWorkbenchApp from "./dev-workbench/DevWorkbenchApp.vue";

const mode = ref<"window" | "widget">();
const sessions = shallowRef<DesktopDevSession[]>([]);
const error = ref(false);
const feedback = useAppFeedback(client);
const english = isAgentEnglish;
let timer: ReturnType<typeof setInterval> | undefined;
let stopTheme: (() => void) | undefined;

function locale(value?: string) {
  setAgentLocale(value);
}
const stopLocale = client.on("locale-changed", (value) => {
  if (value && typeof value === "object" && "locale" in value) locale(String(value.locale));
});
async function refresh() {
  try {
    sessions.value = (await client.devWorkbench.sessions("")).slice(0, 6);
    error.value = false;
  } catch (reason) {
    if (!error.value) {
      void feedback.notifyError(
        reason,
        tAgent("无法读取最近会话", "Could not load recent sessions"),
      );
    }
    error.value = true;
  }
}
void client
  .ready()
  .then((context) => {
    locale(context.locale);
    if (context.widget || context.mode === "widget" || context.mode === "widget-popover") {
      mode.value = "widget";
      const theme = bindModuleTheme(client);
      theme.initialize(context);
      stopTheme = theme.stop;
      void refresh();
      timer = setInterval(refresh, 10000);
    } else {
      mode.value = "window";
    }
  })
  .catch(() => {
    mode.value = "window";
  });
onBeforeUnmount(() => {
  clearInterval(timer);
  stopTheme?.();
  stopLocale();
});
</script>

<template>
  <DevWorkbenchApp v-if="mode === 'window'" />
  <section v-else-if="mode === 'widget'" class="agent-widget">
    <header>
      <strong>Harbor Agent</strong>
      <button @click="client.widgets.openApp({ commandId: 'new-session' })">
        {{ english ? "+ New session" : "+ 新建会话" }}
      </button>
    </header>
    <button v-if="error" @click="refresh">{{ english ? "Retry" : "重试" }}</button>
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
      ><small>{{ item.engine }} · {{ item.status }}</small>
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
