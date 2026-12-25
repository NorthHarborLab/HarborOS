import { customRef, onScopeDispose, ref } from "vue";

export interface ToastFeedback {
  id: number;
  message: string;
  type: "error" | "success";
}

/** Component-scoped feedback: repeated failures reopen the toast, disposal cancels its timer. */
export function useToastFeedback() {
  const notice = ref<ToastFeedback>();
  let sequence = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  function dismiss() {
    clearTimeout(timer);
    timer = undefined;
    notice.value = undefined;
  }
  function feedback(type: ToastFeedback["type"] = "error") {
    return customRef<string>((track, trigger) => {
      let value = "";
      return {
        get() {
          track();
          return value;
        },
        set(next) {
          value = next;
          trigger();
          if (!next) return;
          clearTimeout(timer);
          notice.value = { id: ++sequence, message: next, type };
          timer = setTimeout(dismiss, type === "success" ? 4000 : 7000);
        },
      };
    });
  }
  onScopeDispose(dismiss);
  return { notice, feedback, dismiss };
}
