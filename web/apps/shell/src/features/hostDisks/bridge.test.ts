import { reply } from "../hostServices/nativeTest";
import type { DesktopHostDisksMethod } from "@desktop/contracts";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { createHostDisksClient, dispatchHostDisks } from "@desktop/sdk";
import { canUseHostDisks, createHostDisksBridge } from "./bridge";
import { request } from "../auth/api";

vi.mock("../auth/api", () => ({ request: vi.fn() }));

const read = "host.disk/read";
const format = "host.disk/format";
const raid = "host.disk/raid";
const raidDestroy = "host.disk/raid-destroy";
const luksUnlock = "host.disk/luks-unlock";
const luksExport = "host.disk/luks-header-export";

const granted = new Set<string>();
const controller = new AbortController();
const bridge = createHostDisksBridge({
  signal: controller.signal,
  active: () => true,
  can: (permission) => granted.has(permission),
});
const client = createHostDisksClient(
  async <T>(method: DesktopHostDisksMethod, params: object) =>
    (await dispatchHostDisks(method, params, bridge)) as T,
);

beforeEach(() => {
  granted.clear();
  granted.add(read);
  granted.add(format);
  granted.add(raid);
  granted.add(raidDestroy);
  granted.add(luksUnlock);
  granted.add(luksExport);
  vi.resetAllMocks();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

it("enforces hostDisks capability, entry read permission and granular action permissions", async () => {
  const app = {
    id: "host-disks",
    name: "Harbor Disks",
    description: "",
    icon: "harbor:host-disks",
    protocolVersion: 1 as const,
    version: "1.0.0",
    entryUrl: "https://apps.test",
    permissions: [read],
    optionalPermissions: [format, raid, raidDestroy],
    hostDisks: true,
    defaultSize: { width: 1280, height: 800 },
    minSize: { width: 900, height: 560 },
  };
  expect(canUseHostDisks(app, app, [read, format], format)).toBe(true);
  expect(canUseHostDisks(app, { ...app, hostDisks: false }, [read], read)).toBe(false);
  expect(canUseHostDisks(app, app, [], read)).toBe(false);

  granted.delete(raidDestroy);
  await expect(
    client.scrubRaid({
      idempotencyKey: "idem-1",
      kind: "ScrubRaid",
      targetDevicePath: "/dev/md0",
      expectedIdentityDigest: "ABC",
      raidScrubAction: "repair",
    }),
  ).rejects.toMatchObject({ code: "FORBIDDEN" });
  expect(request).not.toHaveBeenCalled();
});

it("converts numeric operation kinds, safety and journal states", async () => {
  const targetDevicePath = "/dev/md0";
  reply(
    "host/disks/operations/preview",
    {
      kind: 33,
      canExecute: true,
      targetDevicePath,
      targetIdentityDigest: "ABC",
      secondaryIdentityDigests: {},
      topologyVersion: "v",
      safetyState: 4,
      isDestructive: false,
      confirmationCode: "",
      planDigest: "p",
      expiresAtUtc: "2026-01-01T00:00:00Z",
    },
    "POST",
    { kind: 33, targetDevicePath },
  );
  expect(await bridge.previewOperation({ kind: "ScrubRaid", targetDevicePath })).toMatchObject({
    kind: "ScrubRaid",
    safetyState: "Available",
  });
  const result = {
    operationId: 33,
    state: 2,
    irreversibleBoundaryCrossed: false,
    message: "ok",
    startedAtUtc: "start",
    updatedAtUtc: "end",
  };
  const input = {
    targetDevicePath,
    idempotencyKey: "abc",
    expectedIdentityDigest: "ABC",
    raidScrubAction: "check",
  };
  reply("host/disks/operations/submit", result, "POST", {
    ...input,
    kind: 33,
    operationId: expect.any(Number),
  });
  expect((await client.scrubRaid({ ...input, kind: "ScrubRaid" })).status).toBe("Succeeded");
  reply("host/disks/operations/journal", { items: [result] });
  expect(await bridge.getOperation("33")).toMatchObject({
    operationKind: "ScrubRaid",
    targetDeviceSummary: targetDevicePath,
  });
});
it("uses GET for SMART and explicitly opts into waking a drive", async () => {
  const report = {
    devicePath: "/dev/sda",
    assessment: 1,
    hardwareKeyReliable: true,
    protocol: "ata",
    mediaKind: "ssd",
    capacityBytes: 9999,
    sampledAt: "now",
    temperatureCelsius: 32,
    attributes: [],
  };
  reply("host/disks/smart", { items: [report] });
  expect((await bridge.getSmartOverview()).assets[0]).toMatchObject({
    assessment: "Passed",
    latestTemperatureC: 32,
  });
  granted.add("host.disk/smart");
  reply("host/disks/smart?devicePath=%2Fdev%2Fsda&includeStandby=true", { items: [] });
  await bridge.probeSmart({ devicePath: "/dev/sda", allowWake: true });
});
it("augments topology with available desktop permissions", async () => {
  const capabilities = Object.fromEntries(
    "hostAgentConnected sfdiskAvailable partxAvailable udevadmAvailable blkidAvailable wipefsAvailable findmntAvailable mkfsExt4Available e2fsckAvailable resize2fsAvailable mkfsXfsAvailable xfsGrowfsAvailable mkfsVfatAvailable mdadmAvailable cryptsetupAvailable smartctlFallbackAvailable nvmeIoctlSupported sgIoSupported mdKernelSupported dmCryptKernelSupported"
      .split(" ")
      .map((k) => [k, true]),
  );
  reply("host/disks/topology", {
    hostAgentConnected: true,
    topologyComplete: true,
    topologyVersion: "v",
    bootId: "boot",
    sampledAt: "now",
    capabilities,
    disks: [],
    raidArrays: [],
    luksVolumes: [],
    managedMounts: [],
  });
  expect((await bridge.getTopology()).permissions).toMatchObject({
    canFormat: true,
    canMount: false,
  });
});

it("preserves Int64 IDs for journal entries created by another client", async () => {
  vi.mocked(request).mockImplementationOnce(async (url, init, parse) => {
    expect(url).toBe("/api/system/host/disks/operations/journal");
    expect(init?.method).toBe("GET");
    return parse!(
      '{"items":[{"operationId":9007199254740993,"state":6,"irreversibleBoundaryCrossed":true,"message":"recovery","startedAtUtc":"start","updatedAtUtc":"end"}]}',
    );
  });
  expect(await bridge.getOperation("9007199254740993")).toMatchObject({
    id: "9007199254740993",
    status: "RequiresRecovery",
    irreversiblePointReached: true,
  });
});
