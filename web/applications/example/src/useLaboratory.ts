import { createDesktopClient, type DesktopContext } from "@mistyberry/desktop-sdk";
import { formatDesktopTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import type { DesktopClient, LabAction, LabResult } from "./definitions/types";
import { describe } from "./definitions/values";

export function useLaboratory() {
  const client = shallowRef<DesktopClient>();
  const context = shallowRef<DesktopContext>();
  const connected = ref(false);
  const status = ref("正在连接桌面…");
  const busy = ref(false);
  const results = ref<LabResult[]>([]);
  let sequence = 0;
  let stopTheme: (() => void) | undefined;
  const record = (action: string, state: LabResult["state"], value: unknown) => {
    results.value = [
      {
        id: ++sequence,
        action,
        state,
        time: formatDesktopTime(new Date()),
        detail: describe(value),
      },
      ...results.value,
    ].slice(0, 100);
  };
  onMounted(async () => {
    try {
      const current = createDesktopClient();
      client.value = current;
      const theme = bindModuleTheme(current);
      stopTheme = theme.stop;
      current.on("session-ended", () => {
        connected.value = false;
        status.value = "桌面会话已结束，请重新登录";
      });
      context.value = await current.ready();
      theme.initialize(context.value);
      connected.value = true;
      status.value = "已连接桌面";
      record("ready", "passed", {
        appId: context.value.appId,
        instanceId: context.value.instanceId,
        locale: context.value.locale,
        params: context.value.params,
      });
    } catch (error) {
      status.value = `连接失败，请从桌面打开：${describe(error)}`;
      record("ready", "failed", error);
    }
  });
  onBeforeUnmount(() => {
    stopTheme?.();
    client.value?.destroy();
  });
  async function run(action: LabAction, values: Record<string, string> = {}): Promise<boolean> {
    if (busy.value || !connected.value) return false;
    busy.value = true;
    try {
      record(action.id, "passed", await action.run(values));
      return true;
    } catch (error) {
      record(action.id, "failed", error);
      return false;
    } finally {
      busy.value = false;
    }
  }
  return { client, context, connected, status, busy, results, record, run };
}
