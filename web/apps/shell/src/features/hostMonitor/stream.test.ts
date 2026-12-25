import { describe, it, expect, vi } from "vitest";
import { sampleSnapshot } from "../../../../../tests/helpers/monitorSample";
import { createMonitorHub, monitorDecoder } from "./stream";
import { parseHostMonitorSnapshot } from "./json";

describe("desktop monitor push", () => {
  it("assembles byte fragments once, ignores stale frames and resets on loss", () => {
    const receive = vi.fn();
    const decode = monitorDecoder(receive);
    const payload = Buffer.from(
      JSON.stringify({ ...sampleSnapshot, cpu: { ...sampleSnapshot.cpu, modelName: "处理器" } }),
    );
    const split = payload.indexOf("处理器") + 1;
    const parts = [payload.subarray(0, split), payload.subarray(split)].map((bytes, index) => ({
      monitor: "summary",
      sequence: 2,
      count: 2,
      index,
      data: bytes.toString("base64"),
    }));
    decode(parts[1]!);
    expect(receive).not.toHaveBeenCalled();
    parts.forEach(decode);
    parts.forEach(decode);
    expect(receive).toHaveBeenCalledOnce();
    expect(receive.mock.calls[0]?.[0].sample.cpu.modelName).toBe("处理器");
    expect(receive.mock.calls[0]?.[0].sample).not.toHaveProperty("processes");
    decode({ monitor: "unavailable" });
    parts.forEach(decode);
    expect(receive).toHaveBeenCalledTimes(3);
    const oversized = { ...parts[0]!, count: 129 };
    expect(() => decode(oversized)).toThrow();
  });
  it("shares one subscription, strips process data and follows pause and disposal", async () => {
    const restart = vi.fn(),
      card = vi.fn(),
      main = vi.fn();
    const hub = createMonitorHub(restart);
    const owner = new AbortController(),
      window = new AbortController();
    const widget = hub.bind("card", true, () => true, card, owner.signal);
    const subscribe = hub.bind("main", false, () => true, main, window.signal);
    widget("one", { interval: 1000 });
    await Promise.resolve();
    expect(JSON.parse(atob(hub.header()!))).toEqual({ interval: 2000 });
    subscribe("two", { interval: 5000, query: { limit: 200 } });
    await Promise.resolve();
    expect(JSON.parse(atob(hub.header()!))).toEqual({ interval: 5000, query: { limit: 200 } });
    hub.receive({ kind: "snapshot", sample: parseHostMonitorSnapshot(sampleSnapshot) });
    expect(main.mock.calls[0]?.[1].sample.processes).toHaveLength(1);
    expect(card.mock.calls[0]?.[1].sample).not.toHaveProperty("processes");
    const network = card.mock.calls[0]?.[1].sample.networks[0];
    expect(network).toMatchObject({ isPhysical: true, rxBytesPerSec: 65536 });
    expect(network).not.toHaveProperty("ipv4Addresses");
    expect(network).not.toHaveProperty("macAddress");
    expect(main.mock.calls[0]?.[1].sample.sensors.gpus[0].temperatureCelsius).toBe(47.5);
    const popover = vi.fn();
    hub.bind("details", true, () => true, popover, owner.signal)("detail", { interval: 2000 });
    await Promise.resolve();
    expect(popover.mock.calls[0]?.[1].kind).toBe("summary");
    expect(restart).toHaveBeenCalledTimes(2);
    subscribe("new", { interval: 0 });
    subscribe("two");
    await Promise.resolve();
    expect(hub.header()).toBeUndefined();
    expect(card).toHaveBeenLastCalledWith("one", { kind: "status", state: "paused" });
    window.abort();
    await Promise.resolve();
    expect(hub.header()).toBeTruthy();
    owner.abort();
    await Promise.resolve();
    expect(hub.header()).toBeUndefined();
    expect(() => widget("late", { interval: 2000 })).toThrow();
  });
  it("stops delivery immediately when permission is revoked", async () => {
    let allowed = true;
    const hub = createMonitorHub(vi.fn()),
      send = vi.fn();
    hub.bind(
      "card",
      true,
      () => allowed,
      send,
      new AbortController().signal,
    )("id", { interval: 2000 });
    await Promise.resolve();
    allowed = false;
    hub.receive({ kind: "snapshot", sample: parseHostMonitorSnapshot(sampleSnapshot) });
    hub.sync();
    await Promise.resolve();
    expect(send).not.toHaveBeenCalled();
    expect(hub.header()).toBeUndefined();
  });
});
