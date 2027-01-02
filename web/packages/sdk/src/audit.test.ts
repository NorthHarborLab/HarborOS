import type { DesktopAudit } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchAudit } from "./audit";
import { createAuditClient } from "./auditClient";

const id = "257324193587204101";

function service(): DesktopAudit {
  return {
    stats: vi.fn(),
    list: vi.fn(),
    detail: vi.fn(),
    exportOptions: vi.fn(),
    exportHistory: vi.fn(),
    createExport: vi.fn(),
    exportStatus: vi.fn(),
    cancelExport: vi.fn(),
    publishExport: vi.fn(),
    downloadExport: vi.fn(),
  };
}

it("rejects arbitrary audit kinds, routes, fields, periods and identifiers", async () => {
  const audit = service();
  const cases: Array<[string, unknown]> = [
    ["audit.list", { offset: 0, limit: 20, kind: "delivery" }],
    ["audit.list", { offset: -1, limit: 20 }],
    ["audit.list", { offset: 0, limit: 101 }],
    ["audit.list", { offset: 0, limit: 20, from: "2026-10-06T00:00:00+08:00" }],
    ["audit.list", { offset: 0, limit: 20, outcome: "Success" }],
    ...[0, 367, 1.1, "7", null, NaN].map((windowDays): [string, unknown] => [
      "audit.stats",
      { windowDays },
    ]),
    ["audit.stats", { kind: "delivery" }],
    ["audit.stats", { limit: 10 }],
    ["audit.stats", { category: "other" }],
    ["audit.detail", { eventId: "../exports" }],
    ["audit.detail", { eventId: id, kind: "unknown" }],
    ["audit.createExport", { input: { filters: {}, fields: ["eventId", "eventId"] } }],
    ["audit.createExport", { input: { kind: "person", filters: {}, fields: ["eventId"] } }],
    ["audit.downloadExport", { id, downloadUrl: "/api/audit/settings" }],
  ];
  for (const [method, params] of cases)
    expect(() => dispatchAudit(method as never, params, audit)).toThrow(
      expect.objectContaining({ status: 400 }),
    );
  for (const method of Object.values(audit)) expect(method).not.toHaveBeenCalled();
  expect(() => dispatchAudit("audit.list", { offset: 0, limit: 20 })).toThrow(
    expect.objectContaining({ status: 403 }),
  );
});

it("round-trips the fixed audit client for person and system kinds without download URLs", async () => {
  const audit = service();
  const client = createAuditClient(
    async (method, params) => (await dispatchAudit(method, params, audit)) as never,
  );
  await client.stats();
  expect(audit.stats).toHaveBeenCalledWith({});
  await client.stats({ kind: "system", windowDays: 366, operation: "jobs.run", from: undefined });
  expect(audit.stats).toHaveBeenLastCalledWith({
    kind: "system",
    windowDays: 366,
    operation: "jobs.run",
  });
  await client.list({
    offset: 20,
    limit: 20,
    kind: "system",
    category: "operation",
    actorId: undefined,
  });
  expect(audit.list).toHaveBeenCalledExactlyOnceWith({
    offset: 20,
    limit: 20,
    kind: "system",
    category: "operation",
  });
  await client.detail(id, "person");
  expect(audit.detail).toHaveBeenCalledExactlyOnceWith(id, "person");
  await client.createExport(
    {
      fields: ["eventId", "occurredAtUtc"],
      filters: { sourceService: "mistyberry-packages", to: undefined },
    },
    "system",
  );
  expect(audit.createExport).toHaveBeenCalledExactlyOnceWith(
    {
      fields: ["eventId", "occurredAtUtc"],
      filters: { sourceService: "mistyberry-packages" },
    },
    "system",
  );
  await client.publishExport(id);
  await client.downloadExport(id, "system");
  expect(audit.publishExport).toHaveBeenCalledExactlyOnceWith(id, undefined);
  expect(audit.downloadExport).toHaveBeenCalledExactlyOnceWith(id, "system");
});
