import type { MonitorSummary } from "@mistyberry/desktop-sdk";
import type { HostDesktopClient } from "./definitions/types";
import { computed, onBeforeUnmount, ref } from "vue";

export type NetworkRate = NonNullable<MonitorSummary["networks"]>[number];

export function filterNetworks<T extends NetworkRate>(
  networks: readonly T[],
  showVirtual: boolean,
): T[] {
  return networks.filter((net) => showVirtual || (net.isPhysical && !net.isLoopback));
}

const key = "mistyberry:host-monitor:show-virtual";
export function useVirtualNetworks(client: HostDesktopClient) {
  const enabled = ref(false);
  let channel: BroadcastChannel | undefined;
  let disposed = false;
  let changed = false;

  // Widgets cannot read application storage. Only share this display flag between same-origin views.
  async function connect() {
    const context = await client.ready();
    if (disposed) return;
    if (typeof BroadcastChannel !== "undefined") {
      channel = new BroadcastChannel(
        JSON.stringify([key, context.environmentId, context.accountId, context.appId]),
      );
      channel.onmessage = ({ data }: MessageEvent<unknown>) => {
        if (typeof data === "boolean") {
          changed = true;
          enabled.value = data;
        } else if (data === "request" && !context.widget) channel?.postMessage(enabled.value);
      };
    }
    if (context.widget) {
      channel?.postMessage("request");
      return;
    }
    const entry = await client.storage.get<string | boolean>(key);
    if (disposed || changed) return;
    enabled.value = entry?.value === true || entry?.value === "true";
    channel?.postMessage(enabled.value);
  }

  void connect().catch(() => {
    // The default is physical interfaces only when preferences are unavailable.
  });
  onBeforeUnmount(() => {
    disposed = true;
    channel?.close();
  });

  return computed({
    get: () => enabled.value,
    set(value: boolean) {
      changed = true;
      enabled.value = value;
      channel?.postMessage(value);
      void client.storage.set(key, String(value), { ttlMs: null }).catch(() => undefined);
    },
  });
}
