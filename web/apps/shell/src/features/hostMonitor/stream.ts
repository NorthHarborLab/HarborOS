import type { MonitorFrame, MonitorSubscription, MonitorSummary } from "@desktop/contracts";
import { parseMonitorSummary, parseHostMonitorSnapshot } from "./json";

// A decoder lives for one connection. Never mix an incomplete sample with a reconnect.
export function monitorDecoder(receive: (event: MonitorFrame) => void) {
  let chunks: string[] = [];
  let sequence = 0,
    count = 0,
    kind = "";
  return (value: object & { monitor: unknown }) => {
    if (value.monitor === "forbidden" || value.monitor === "unavailable") {
      chunks = [];
      sequence = 0;
      receive({ kind: "status", state: value.monitor });
      return;
    }
    if (value.monitor !== "summary" && value.monitor !== "snapshot")
      throw new Error("监控事件类型无效");
    if (
      !("sequence" in value) ||
      typeof value.sequence !== "number" ||
      !Number.isSafeInteger(value.sequence) ||
      value.sequence <= 0 ||
      !("index" in value) ||
      !("count" in value) ||
      typeof value.count !== "number" ||
      !Number.isInteger(value.count) ||
      value.count < 1 ||
      value.count > 128 ||
      !("data" in value) ||
      typeof value.data !== "string" ||
      value.data.length > 262144
    )
      throw new Error("监控分片格式无效");
    if (value.index === 0) {
      if (value.sequence <= sequence) return;
      sequence = value.sequence;
      count = value.count;
      kind = value.monitor;
      chunks = [];
    }
    if (
      sequence !== value.sequence ||
      count !== value.count ||
      kind !== value.monitor ||
      value.index !== chunks.length
    )
      return;
    chunks.push(atob(value.data));
    if (chunks.length !== count) return;
    const payload: unknown = JSON.parse(
      new TextDecoder().decode(Uint8Array.from(chunks.join(""), (c) => c.charCodeAt(0))),
    );
    chunks = [];
    receive(
      kind === "summary"
        ? { kind: "summary", sample: parseMonitorSummary(payload) }
        : { kind: "snapshot", sample: parseHostMonitorSnapshot(payload) },
    );
  };
}
type Listener = {
  id: string;
  widget: boolean;
  options: MonitorSubscription;
  allowed: () => boolean;
  send: (id: string, event: MonitorFrame) => void;
};
export function createMonitorHub(reconnect: () => void) {
  const listeners = new Map<string, Listener>();
  let header: string | undefined;
  // Keep at most one minute of hardware history so the popover opens with a real trend.
  const history: MonitorSummary[] = [];
  let latest: MonitorSummary | undefined;
  let state: MonitorFrame | undefined;
  let scheduled = false;
  function deliver(listener: Listener, event: MonitorFrame) {
    if (listener.allowed()) listener.send(listener.id, event);
  }
  function receive(event: MonitorFrame) {
    if (event.kind === "status") {
      state = event;
      if (event.state === "forbidden") {
        latest = undefined;
        history.length = 0;
      }
    } else {
      state = undefined;
      const { sampledAtUtc, hostAgentConnected, cpu, memory, disks } = event.sample;
      const networks = event.sample.networks?.map(
        ({ name, isUp, isLoopback, isPhysical, rxBytesPerSec, txBytesPerSec }) => ({
          name,
          isUp,
          isLoopback,
          isPhysical,
          rxBytesPerSec,
          txBytesPerSec,
        }),
      );
      latest = { sampledAtUtc, hostAgentConnected, cpu, memory, disks, networks };
      if (history.at(-1)?.sampledAtUtc !== sampledAtUtc) history.push(latest);
      while (
        history.length > 60 ||
        (history.length > 1 &&
          Date.parse(sampledAtUtc) - Date.parse(history[0]!.sampledAtUtc) > 60000)
      )
        history.shift();
    }
    for (const listener of listeners.values()) {
      if (listener.widget && event.kind !== "status" && latest)
        deliver(listener, { kind: "summary", sample: latest });
      else deliver(listener, event);
    }
  }
  function sync() {
    if (scheduled) return;
    scheduled = true;
    queueMicrotask(() => {
      scheduled = false;
      const active = Array.from(listeners.values()).filter((l) => l.allowed());
      const main = active.find((l) => !l.widget);
      const subscription = main
        ? { interval: main.options.interval, query: main.options.query ?? {} }
        : active.length
          ? { interval: 2000 }
          : undefined;
      const next = subscription?.interval
        ? btoa(String.fromCharCode(...new TextEncoder().encode(JSON.stringify(subscription))))
        : undefined;
      if (!active.length) {
        latest = undefined;
        history.length = 0;
        state = undefined;
      }
      if (subscription?.interval === 0) receive({ kind: "status", state: "paused" });
      if (header !== next) {
        header = next;
        reconnect();
      }
    });
  }
  function bind(
    key: string,
    widget: boolean,
    allowed: Listener["allowed"],
    send: Listener["send"],
    signal: AbortSignal,
  ) {
    const remove = () => {
      if (listeners.delete(key)) sync();
    };
    signal.addEventListener("abort", remove, { once: true });
    return (id: string, options?: MonitorSubscription) => {
      if (!options) {
        if (listeners.get(key)?.id === id) remove();
        return;
      }
      if (signal.aborted || !allowed()) throw new Error("监控订阅未获授权");
      const listener = { id, options, widget, allowed, send };
      listeners.set(key, listener);
      if (widget) for (const sample of history) deliver(listener, { kind: "summary", sample });
      if (widget && state) deliver(listener, state);
      sync();
    };
  }
  return {
    bind,
    receive,
    sync,
    header: () => header,
    disconnect() {
      if (header) receive({ kind: "status", state: "disconnected" });
    },
  };
}
