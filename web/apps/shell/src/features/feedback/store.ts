import { computed, ref } from "vue";
import { defineStore } from "pinia";
import type {
  DesktopFeedback,
  DesktopMessageButton,
  DesktopMessageOptions,
  DesktopMessageResult,
  DesktopTipOptions,
} from "@desktop/contracts";

interface MessageEntry {
  id: number;
  options: DesktopMessageOptions;
  resolve(result: DesktopMessageResult): void;
}

export interface DesktopTipEntry extends Required<Omit<DesktopTipOptions, "durationMs">> {
  id: number;
  durationMs: number;
}

const titles = {
  info: "提示",
  success: "操作成功",
  warning: "请注意",
  error: "发生错误",
  failed: "操作失败",
  question: "请确认",
} as const;

export const useDesktopFeedbackStore = defineStore("desktop-feedback", () => {
  const current = ref<MessageEntry>();
  const queue: MessageEntry[] = [];
  const tips = ref<DesktopTipEntry[]>([]);
  const timers = new Map<number, ReturnType<typeof setTimeout>>();
  let sequence = 0;

  const message = (options: DesktopMessageOptions) =>
    new Promise<DesktopMessageResult>((resolve) => {
      const type = options.type ?? "info";
      queue.push({
        id: ++sequence,
        options: {
          ...options,
          type,
          title: options.title?.trim() || titles[type],
          buttons: options.buttons?.length ? options.buttons : defaultButtons(type),
        },
        resolve,
      });
      showNext();
    });

  const question = async (content: string, title?: string, confirmLabel = "确认") => {
    const result = await message({
      type: "question",
      title,
      content,
      buttons: [
        { id: "cancel", label: "取消", variant: "secondary", autofocus: true },
        { id: "confirm", label: confirmLabel, variant: "primary" },
      ],
    });
    return result.buttonId === "confirm";
  };

  const confirm = message;

  async function tip(options: DesktopTipOptions): Promise<void> {
    const type = options.type ?? "info";
    const durationMs =
      options.durationMs ?? (type === "success" ? 4_000 : type === "info" ? 5_000 : 7_000);
    const entry: DesktopTipEntry = {
      id: ++sequence,
      type,
      content: options.content,
      durationMs,
      icon: options.icon ?? true,
    };
    tips.value.push(entry);
    while (tips.value.length > 4) dismissTip(tips.value[0]!.id);
    timers.set(
      entry.id,
      setTimeout(() => dismissTip(entry.id), durationMs),
    );
  }

  function choose(buttonId: string | null): void {
    const entry = current.value;
    if (!entry) return;
    current.value = undefined;
    entry.resolve({ buttonId });
    showNext();
  }

  function dismissTip(id: number): void {
    clearTimeout(timers.get(id));
    timers.delete(id);
    tips.value = tips.value.filter((item) => item.id !== id);
  }

  function reset(): void {
    current.value?.resolve({ buttonId: null });
    current.value = undefined;
    for (const entry of queue.splice(0)) entry.resolve({ buttonId: null });
    for (const timer of timers.values()) clearTimeout(timer);
    timers.clear();
    tips.value = [];
  }

  function showNext(): void {
    current.value ??= queue.shift();
  }

  const api: DesktopFeedback = { message, tip };
  return {
    current,
    tips,
    active: computed(() => current.value?.options),
    api,
    message,
    confirm,
    question,
    tip,
    choose,
    dismissTip,
    reset,
  };
});

function defaultButtons(type: DesktopMessageOptions["type"]): DesktopMessageButton[] {
  if (type === "question")
    return [
      { id: "cancel", label: "取消", variant: "secondary", autofocus: true },
      { id: "confirm", label: "确认", variant: "primary" },
    ];
  return [{ id: "ok", label: "知道了", variant: "primary", autofocus: true }];
}
