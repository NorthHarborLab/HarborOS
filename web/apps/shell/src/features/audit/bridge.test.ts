import { expect, it, vi } from "vitest";
import { check, http, manifest, options, reply } from "../identityAdministration/kernelTest";
import { canUseAuditManagement, createAuditManagementBridge } from "./bridge";

const event = {
  id: "123",
  category: "auth",
  action: "auth.login",
  actorUsername: "ada",
  target: "1",
  outcome: "success",
  detail: "=2+2",
  clientIp: "::1",
  createdAtMs: Date.parse("2026-11-02T10:00Z"),
};
const page = {
  items: [event, { ...event, id: "124", actorUsername: "bob", outcome: "failed" }],
  activeMonth: "2026-11",
};
const months = { months: ["2026-11", "2026-10"] };
it("allows both audit views with the unified app gate", () => {
  const app = manifest({ auditManagement: "person" });
  expect(canUseAuditManagement(app, app, ["read"], "system", "audit.system/export")).toBe(true);
  expect(canUseAuditManagement(app, manifest({}), ["read"], "person", "audit.event/read")).toBe(
    false,
  );
});
it("loads months and events with kernel query keys, paging locally and reusing details", async () => {
  reply(months, page);
  const bridge = createAuditManagementBridge(options());
  expect(await bridge.months()).toEqual(months.months);
  const result = await bridge.list({
    month: "2026-11",
    sourceService: "auth",
    search: "login ok",
    limit: 1,
    offset: 1,
  });
  expect(result).toMatchObject({
    total: 2,
    items: [
      {
        actorName: "bob",
        eventId: "124",
        category: "login",
        operation: "auth.login",
        outcome: "Failed",
      },
    ],
  });
  expect(await bridge.detail("124")).toEqual(result.items[0]);
  check(0, "GET", "/api/system/audit/months");
  check(
    1,
    "GET",
    "/api/system/audit/events?month=2026-11&category=auth&search=login+ok&limit=1000",
  );
  expect(http).toHaveBeenCalledTimes(2);
});
it("computes outcomes, breakdowns and daily trends over selected months", async () => {
  reply(months, page, {
    items: [
      { ...event, id: "125", createdAtMs: Date.parse("2026-10-31T09:00Z"), outcome: "denied" },
    ],
    activeMonth: "2026-10",
  });
  const stats = await createAuditManagementBridge(options()).stats({
    from: "2026-10-30",
    to: "2026-11-03",
  });
  expect(stats).toMatchObject({
    total: 3,
    outcomes: { succeeded: 1, failed: 1, denied: 1 },
    topOperations: [{ key: "auth.login", count: 3 }],
    dailyTrend: [
      { date: "2026-10-31", total: 1 },
      { date: "2026-11-02", total: 2 },
    ],
  });
  check(2, "GET", "/api/system/audit/events?month=2026-10&limit=1000");
});
it.each(["csv", "json"] as const)(
  "exports filtered %s in memory with no server export request",
  async (format) => {
    reply(page);
    const bridge = createAuditManagementBridge(options());
    const link = { download: "", href: "", click: vi.fn() };
    vi.stubGlobal("document", { createElement: () => link });
    const create = vi.spyOn(URL, "createObjectURL").mockReturnValue("blob:test");
    const revoke = vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
    const info = await bridge.createExport({
      fields: ["eventId", "reason"],
      filters: { outcome: "Succeeded" },
      format,
    });
    expect(info).toMatchObject({ status: "succeeded", rowCount: 1 });
    expect((await bridge.exportHistory()).items).toEqual([info]);
    await bridge.downloadExport(info.id);
    expect(link.click).toHaveBeenCalledOnce();
    expect(link.download.endsWith("." + format)).toBe(true);
    const text = await (create.mock.calls[0]![0] as Blob).text();
    if (format === "json") expect(JSON.parse(text)).toEqual([{ eventId: "123", reason: "=2+2" }]);
    else expect(text).toBe('eventId,reason\r\n"123","\'=2+2"');
    await vi.waitFor(() => expect(revoke).toHaveBeenCalledWith("blob:test"));
    expect(http).toHaveBeenCalledOnce();
  },
);
it("isolates exports by bridge, kind and window lifetime", async () => {
  const opts = options(),
    bridge = createAuditManagementBridge(opts);
  reply(page);
  const info = await bridge.createExport({ fields: ["eventId"], filters: {} });
  await expect(
    createAuditManagementBridge(options()).downloadExport(info.id),
  ).rejects.toMatchObject({ status: 403 });
  await expect(bridge.exportStatus(info.id, "system")).rejects.toMatchObject({ status: 403 });
  expect((await bridge.cancelExport(info.id)).status).toBe("cancelled");
  await expect(bridge.downloadExport(info.id)).rejects.toMatchObject({ status: 404 });
  opts.controller.abort();
  await expect(bridge.exportHistory()).rejects.toMatchObject({ status: 403 });
});
