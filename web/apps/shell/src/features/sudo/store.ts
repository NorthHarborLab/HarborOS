import { defineStore } from "pinia";
import { computed, ref, watch } from "vue";
import type { DesktopSudoStatus } from "@desktop/contracts";
import { ApiError } from "../auth/api";
import { useAuthStore } from "../auth/store";
import { elevateSudo, getSudoStatus, revokeSudo } from "./api";

interface PendingWaiter {
  resolve(status: DesktopSudoStatus): void;
  reject(reason: unknown): void;
  cleanup?: () => void;
}

function createCancelledError(): Error {
  return Object.assign(new Error("已取消 Sudo 提权验证"), {
    code: "USER_CANCELLED",
    status: 400,
  });
}

function errorMessage(error: unknown): string {
  if (error instanceof ApiError || error instanceof Error) return error.message;
  return "Sudo 提权验证未通过，请重试";
}

export const useSudoStore = defineStore("desktop-sudo", () => {
  const auth = useAuthStore();
  const status = ref<DesktopSudoStatus>();
  const promptOpen = ref(false);
  const promptAppName = ref("");
  const promptReason = ref("");
  const requireMfa = ref(false);
  const busy = ref(false);
  const revoking = ref(false);
  const error = ref("");
  const nowMs = ref(Date.now());
  let tickTimer: ReturnType<typeof setInterval> | undefined;
  let waiters: PendingWaiter[] = [];

  function stopTicker(): void {
    if (tickTimer !== undefined) {
      clearInterval(tickTimer);
      tickTimer = undefined;
    }
  }

  function syncTicker(): void {
    const active = Boolean(status.value?.elevated && status.value.elevatedUntil);
    if (active && tickTimer === undefined) {
      nowMs.value = Date.now();
      tickTimer = setInterval(() => {
        nowMs.value = Date.now();
      }, 1_000);
    } else if (!active) {
      stopTicker();
    }
  }

  const remainingSeconds = computed(() => {
    const current = status.value;
    if (!current || !current.elevated) return 0;
    if (current.elevatedUntil) {
      const until = Date.parse(current.elevatedUntil);
      if (Number.isFinite(until)) {
        return Math.max(0, Math.ceil((until - nowMs.value) / 1_000));
      }
    }
    return Math.max(0, current.remainingSeconds);
  });

  const isElevated = computed(() => Boolean(status.value?.elevated && remainingSeconds.value > 0));

  const remainingLabel = computed(() => {
    const total = remainingSeconds.value;
    const minutes = Math.floor(total / 60);
    const seconds = total % 60;
    return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
  });

  function applyStatus(next: DesktopSudoStatus): DesktopSudoStatus {
    nowMs.value = Date.now();
    status.value = next;
    if (auth.user) {
      auth.user = {
        ...auth.user,
        allowSudo: next.allowSudo,
        isSuperAdmin: next.isSuperAdmin,
        sudoElevated: next.elevated,
        sudoElevatedUntil: next.elevatedUntil,
        hostAgentConnected: next.hostAgentConnected,
      };
    }
    syncTicker();
    return next;
  }

  function rejectAllWaiters(reason: unknown): void {
    const pending = waiters;
    waiters = [];
    for (const waiter of pending) {
      waiter.cleanup?.();
      waiter.reject(reason);
    }
  }

  function resolveAllWaiters(next: DesktopSudoStatus): void {
    const pending = waiters;
    waiters = [];
    for (const waiter of pending) {
      waiter.cleanup?.();
      waiter.resolve(next);
    }
  }

  function closePromptState(): void {
    promptOpen.value = false;
    promptAppName.value = "";
    promptReason.value = "";
    busy.value = false;
    error.value = "";
  }

  watch(
    () => auth.user,
    (user) => {
      if (!user) {
        stopTicker();
        status.value = undefined;
        closePromptState();
        rejectAllWaiters(createCancelledError());
        return;
      }
      if (
        status.value === undefined &&
        (user.sudoElevated !== undefined ||
          user.allowSudo !== undefined ||
          user.isSuperAdmin !== undefined)
      ) {
        const until = user.sudoElevatedUntil ?? null;
        const parsedUntil = until ? Date.parse(until) : Number.NaN;
        const remaining =
          user.sudoElevated && Number.isFinite(parsedUntil)
            ? Math.max(0, Math.ceil((parsedUntil - Date.now()) / 1_000))
            : user.sudoElevated
              ? 900
              : 0;
        status.value = {
          allowSudo: Boolean(user.allowSudo || user.isSuperAdmin),
          isSuperAdmin: Boolean(user.isSuperAdmin),
          elevated: Boolean(user.sudoElevated && remaining > 0),
          elevatedUntil: until,
          remainingSeconds: remaining,
          requireMfa: false,
          hostAgentConnected: user.hostAgentConnected ?? true,
        };
        syncTicker();
      }
    },
    { immediate: true },
  );

  watch(isElevated, (elevated) => {
    if (!elevated && status.value?.elevated) {
      status.value = {
        ...status.value,
        elevated: false,
        remainingSeconds: 0,
      };
      if (auth.user?.sudoElevated) {
        auth.user = {
          ...auth.user,
          sudoElevated: false,
        };
      }
      stopTicker();
    }
  });

  async function refreshStatus(signal?: AbortSignal): Promise<DesktopSudoStatus> {
    const next = await getSudoStatus(signal);
    return applyStatus(next);
  }

  async function requestElevation(options?: {
    appName?: string;
    reason?: string;
    signal?: AbortSignal;
  }): Promise<DesktopSudoStatus> {
    const current = await refreshStatus(options?.signal);
    if (current.elevated && remainingSeconds.value > 0) {
      return {
        ...current,
        remainingSeconds: remainingSeconds.value,
      };
    }
    if (!current.allowSudo && !current.isSuperAdmin) {
      throw Object.assign(new Error("当前账号未获授 Sudo 管理员提权权限"), {
        code: "sudo_not_permitted",
        status: 403,
      });
    }
    options?.signal?.throwIfAborted();
    if (!promptOpen.value) {
      promptAppName.value = options?.appName ?? "";
      promptReason.value = options?.reason ?? "";
      requireMfa.value = current.requireMfa;
      error.value = "";
      promptOpen.value = true;
    } else {
      if (!promptAppName.value && options?.appName) promptAppName.value = options.appName;
      if (!promptReason.value && options?.reason) promptReason.value = options.reason;
      if (current.requireMfa) requireMfa.value = true;
    }
    return await new Promise<DesktopSudoStatus>((resolve, reject) => {
      const waiter: PendingWaiter = { resolve, reject };
      if (options?.signal) {
        const onAbort = () => {
          const index = waiters.indexOf(waiter);
          if (index >= 0) waiters.splice(index, 1);
          waiter.cleanup?.();
          if (waiters.length === 0 && !busy.value) {
            closePromptState();
          }
          reject(options.signal?.reason ?? new DOMException("提权请求已中止", "AbortError"));
        };
        options.signal.addEventListener("abort", onAbort, { once: true });
        waiter.cleanup = () => options.signal?.removeEventListener("abort", onAbort);
      }
      waiters.push(waiter);
    });
  }

  async function submitElevation(password: string, mfaCode?: string): Promise<void> {
    if (busy.value) return;
    if (!password) {
      error.value = "请输入当前 Linux 登录密码";
      return;
    }
    const normalizedMfa = mfaCode?.trim() ?? "";
    if (requireMfa.value && !/^\d{6}$/.test(normalizedMfa)) {
      error.value = "请输入 6 位双因素动态验证码";
      return;
    }
    busy.value = true;
    error.value = "";
    try {
      const next = await elevateSudo({
        password,
        ...(normalizedMfa ? { mfaCode: normalizedMfa } : {}),
      });
      const applied = applyStatus(next);
      closePromptState();
      resolveAllWaiters(applied);
    } catch (caught: unknown) {
      if (
        caught instanceof ApiError &&
        (caught.code === "mfa_required" || caught.code === "sudo_mfa_required")
      ) {
        requireMfa.value = true;
      }
      error.value = errorMessage(caught);
    } finally {
      busy.value = false;
    }
  }

  function cancelElevation(): void {
    if (busy.value) return;
    closePromptState();
    rejectAllWaiters(createCancelledError());
  }

  async function revoke(signal?: AbortSignal): Promise<DesktopSudoStatus> {
    if (revoking.value) {
      return (
        status.value ?? {
          allowSudo: false,
          isSuperAdmin: false,
          elevated: false,
          elevatedUntil: null,
          remainingSeconds: 0,
          requireMfa: false,
          hostAgentConnected: true,
        }
      );
    }
    revoking.value = true;
    try {
      const next = await revokeSudo(signal);
      return applyStatus(next);
    } finally {
      revoking.value = false;
    }
  }

  return {
    status,
    promptOpen,
    promptAppName,
    promptReason,
    requireMfa,
    busy,
    revoking,
    error,
    remainingSeconds,
    remainingLabel,
    isElevated,
    applyStatus,
    refreshStatus,
    requestElevation,
    submitElevation,
    cancelElevation,
    revoke,
  };
});
