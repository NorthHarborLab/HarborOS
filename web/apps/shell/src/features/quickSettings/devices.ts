import { onBeforeUnmount, ref, shallowRef } from "vue";
import { ApiError, request } from "../auth/api";

export interface AudioState {
  volume: number;
  muted: boolean;
}
export interface Network {
  device: string;
  bssid: string;
  ssid: string;
  signal: number;
  security: string;
  connected: boolean;
}
export interface WifiState {
  enabled: boolean;
  networks: Network[];
}
export type WifiChange =
  | { operation: "enable" | "disable" }
  | { operation: "connect" | "disconnect"; device: string; bssid: string; password?: string };

export function useDevice<T, Change>(path: string) {
  const state = shallowRef<T>();
  const busy = ref(false);
  const error = ref("");
  const errorCode = ref("");
  const controller = new AbortController();
  onBeforeUnmount(() => controller.abort());

  async function update(change?: Change, query = "") {
    if (busy.value || controller.signal.aborted) return false;
    busy.value = true;
    error.value = "";
    try {
      state.value = await request<T>(path + query, {
        method: change ? "POST" : "GET",
        signal: AbortSignal.any([controller.signal, AbortSignal.timeout(45_000)]),
        body: change ? JSON.stringify(change) : undefined,
      });
      errorCode.value = "";
      return true;
    } catch (cause) {
      errorCode.value = cause instanceof ApiError ? cause.code : "request_failed";
      if (!change || (cause instanceof ApiError && cause.status === 403)) state.value = undefined;
      error.value =
        cause instanceof ApiError ? cause.message : "无法确认主机状态，请检查连接后刷新";
      return false;
    } finally {
      busy.value = false;
    }
  }
  return { state, busy, error, errorCode, update, signal: controller.signal };
}
