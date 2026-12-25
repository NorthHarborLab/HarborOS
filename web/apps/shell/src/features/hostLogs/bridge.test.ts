import { reply } from "../hostServices/nativeTest";
import type { DesktopHostLogsMethod } from "@desktop/contracts";
import { afterEach, beforeEach, it, expect, vi } from "vitest";
import { createHostLogsClient, dispatchHostLogs } from "@desktop/sdk";
import { canUseHostLogs, createHostLogsBridge } from "./bridge";
import { request } from "../auth/api";
vi.mock("../auth/api", () => ({ request: vi.fn() }));
const read = "host.logs/read";
const granted = new Set<string>();
const controller = new AbortController();
const bridge = createHostLogsBridge({
  signal: controller.signal,
  active: () => true,
  can: (permission) => granted.has(permission),
});
const client = createHostLogsClient(
  async <T>(method: DesktopHostLogsMethod, params: object) =>
    (await dispatchHostLogs(method, params, bridge)) as T,
);
beforeEach(() => {
  granted.clear();
  granted.add(read);
  vi.resetAllMocks();
});
afterEach(() => {
  vi.unstubAllGlobals();
});
it("rechecks installed capability, entry permission and session before returning data", async () => {
  const app = {
    id: "host-logs",
    name: "app",
    description: "",
    icon: "Box",
    protocolVersion: 1 as const,
    version: "1",
    entryUrl: "https://apps.test",
    permissions: [read],
    hostLogs: true,
    defaultSize: { width: 900, height: 500 },
    minSize: { width: 400, height: 300 },
  };
  expect(canUseHostLogs(app, app, [read], read)).toBe(true);
  expect(canUseHostLogs(app, { ...app, hostLogs: false }, [read], read)).toBe(false);
  expect(canUseHostLogs(app, app, [], read)).toBe(false);
  await expect(dispatchHostLogs("hostLogs.sources", {})).rejects.toMatchObject({
    code: "FORBIDDEN",
  });
  vi.mocked(request).mockResolvedValueOnce({});
  const pending = client.sources();
  granted.delete(read);
  await expect(pending).rejects.toMatchObject({ code: "FORBIDDEN" });
  await expect(client.sources()).rejects.toMatchObject({ code: "FORBIDDEN" });
  expect(request).toHaveBeenCalledTimes(1);
});

it("rejects malformed responses", async () => {
  reply("host/logs", {});
  await expect(client.sources()).rejects.toThrow();
});
it("encodes journal filters and adapts entries and units", async () => {
  const journal = {
    collectedAtMs: 1000,
    entries: [{ timestampMs: 1000, unit: "demo.service", priority: "err", pid: 0, message: "a b" }],
  };
  reply("host/logs?unit=demo.service&priority=err&search=a+b&lines=50", journal);
  expect(
    await client.query({ unit: "demo.service", priority: "err", search: "a b", limit: 50 }),
  ).toMatchObject({
    totalReturned: 1,
    items: [{ message: "a b", timestamp: "1970-01-01T00:00:01.000Z", pid: null }],
  });
  reply("host/logs", journal);
  expect((await client.sources()).units).toEqual(["demo.service"]);
});
it("maps toolchain binaries", async () => {
  reply("host/toolchain", {
    osDescription: "Ubuntu",
    kernelVersion: "6.18",
    architecture: "X64",
    aptSources: [{ entry: "deb stable", filePath: "/etc/apt/sources.list" }],
    items: [
      { name: "git", category: "tools", installed: true, binaryPath: "/bin/git", version: "1" },
    ],
  });
  expect(await client.toolchains()).toMatchObject({
    installedCount: 1,
    osDescription: "Ubuntu",
    kernelVersion: "6.18",
    architecture: "X64",
    registries: [{ ecosystem: "apt", source: "deb stable", configPath: "/etc/apt/sources.list" }],
    toolchains: [{ executablePath: "/bin/git" }],
  });
});
it("rejects unsafe units and out-of-range parameters", async () => {
  for (const query of [
    { unit: "--all" },
    { limit: 1001 },
    { sinceMinutes: 10081 },
    { priority: "notice" },
    { command: "test" },
  ])
    await expect(dispatchHostLogs("hostLogs.query", { query }, bridge)).rejects.toMatchObject({
      code: "INVALID_ARGUMENT",
    });
  expect(request).not.toHaveBeenCalled();
});
it("requires an explicit size and confirmation to vacuum", async () => {
  const input = { retainDays: 30, confirmed: true } as const;
  await expect(client.cleanup(input)).rejects.toMatchObject({ code: "FORBIDDEN" });
  granted.add("host.logs/manage");
  await expect(client.cleanup(input)).rejects.toThrow("maxSizeMb");
  const sized = { ...input, maxSizeMb: 256 };
  reply("host/logs/vacuum", { ok: true }, "POST", { maxSizeMb: 256 });
  expect(await bridge.cleanup(sized)).toEqual({ retainDays: 30 });
});

it("allows the desktop SDK to vacuum only after choosing a size in MiB", async () => {
  granted.add("host.logs/manage");
  const prompt = vi
    .fn()
    .mockReturnValueOnce(null)
    .mockReturnValueOnce("15")
    .mockReturnValueOnce("512");
  vi.stubGlobal("window", { prompt });
  const input = { retainDays: 7, confirmed: true } as const;
  await expect(client.cleanup(input)).rejects.toMatchObject({ name: "AbortError" });
  await expect(client.cleanup(input)).rejects.toThrow("maxSizeMb");
  expect(request).not.toHaveBeenCalled();
  reply("host/logs/vacuum", { ok: true }, "POST", { maxSizeMb: 512 });
  await client.cleanup(input);
  expect(prompt).toHaveBeenCalledWith(expect.stringContaining("MiB"));
});
