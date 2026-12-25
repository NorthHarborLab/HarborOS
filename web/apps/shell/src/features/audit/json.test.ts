import { expect, it } from "vitest";
import { parseAuditExport, parseAuditExportPage, parseAuditRecord, parseAuditStats } from "./json";

const published = {
  completedAt: null,
  id: "257324193587204101",
  status: "published",
  rowCount: 21,
  createdAt: "2026-10-12T00:00:00Z",
  expiresAt: "2026-10-13T00:00:00Z",
  progress: 100,
  attemptCount: 1,
  cancellationRequested: false,
  errorCode: null,
  errorMessage: null,
};

it("reopens export history containing a published download without blocking new exports", () => {
  expect(parseAuditExportPage({ items: [published], total: 1 })).toEqual({
    items: [published],
    total: 1,
  });
  expect(parseAuditExport(published).status).toBe("published");
});

it("continues rejecting unknown export states and private credential fields", () => {
  expect(() => parseAuditExport({ ...published, status: "unknown" })).toThrow();
  expect(() => parseAuditExport({ ...published, encryptedCredential: "private" })).toThrow();
});

it("parses audit records and actor snapshots without organization fields", () => {
  expect(
    parseAuditRecord({
      eventId: "257324193587204101",
      outcome: "Succeeded",
      initiator: { actorId: "admin", displayName: "管理员", kind: "person" },
    }),
  ).toEqual({
    eventId: "257324193587204101",
    outcome: "Succeeded",
    initiator: { actorId: "admin", displayName: "管理员", kind: "person" },
  });
  expect(() =>
    parseAuditRecord({
      eventId: "257324193587204101",
      initiator: { actorId: "admin", displayName: "管理员", kind: "person", extra: [] },
    }),
  ).toThrow();
});

it("accepts partial audit projections and rejects malformed or unauthorized statistics", () => {
  const stats = {
    from: "2026-01-01T16:00:00Z",
    to: "2026-01-02T16:00:00+00:00",
    total: 2,
    readableFields: ["actorId", "occurredAtUtc"],
    dailyTrend: [{ date: "2026-01-02", total: 2 }],
    topActors: [{ key: "a", label: null, count: 1 }],
  };
  expect(parseAuditStats(stats)).toEqual(stats);
  const outcomes = { succeeded: 1, failed: 0, denied: 1 };
  const full = {
    ...stats,
    outcomes,
    readableFields: [...stats.readableFields, "outcome", "category"],
    categories: [{ key: "login", count: 1 }],
    dailyTrend: [{ ...stats.dailyTrend[0], ...outcomes }],
  };
  expect(parseAuditStats(full)).toEqual(full);
  for (const patch of [
    { outcomes },
    { total: -1 },
    { from: stats.to },
    { readableFields: ["other"] },
    { topActors: [{ key: "a", label: "hidden", count: 1 }] },
    { topServices: [] },
    { dailyTrend: [{ date: "2026-02-30", total: 2 }] },
    { dailyTrend: full.dailyTrend },
    { unknown: true },
    { topActors: [{ key: "a", count: 1.5 }] },
  ])
    expect(() => parseAuditStats({ ...stats, ...patch })).toThrow(
      expect.objectContaining({ code: "INVALID_RESPONSE" }),
    );
});
