import type { DesktopAiCliQuotasResponse, DesktopAiUsageOverview } from "@mistyberry/desktop-sdk";
import { reactive } from "vue";
import { describe, expect, it } from "vitest";
import { createUsageLiveSync, mergeQuotaSnapshots } from "./usageLiveSync";

describe("createUsageLiveSync", () => {
  it("merges delayed per-engine replies and respects a newer logout", () => {
    const capturedAt = "2026-12-24T12:00:00Z";
    const engine = {
      engine: "agy" as const,
      capturedAt,
      enabled: true,
      available: true,
      loginRequired: false,
      displayName: "AGY",
      version: null,
      accountType: null,
      warnings: [],
      fromCache: false,
      quotas: [{ label: "week", remainingPercent: 42, resetsAt: null }],
    };
    const merged = mergeQuotaSnapshots(
      { capturedAt, engines: [engine] },
      { capturedAt, engines: [{ ...engine, engine: "codex" }] },
    );
    const newer = "2026-12-24T12:01:00Z";
    const logout = mergeQuotaSnapshots(merged, {
      capturedAt: newer,
      engines: [{ ...engine, capturedAt: newer, loginRequired: true, quotas: [] }],
    });
    expect(mergeQuotaSnapshots(logout, merged).engines.map((item) => item.quotas.length)).toEqual([
      0, 1,
    ]);
  });

  it("preserves unexpired windows on transient empty readings while dropping expired ones", () => {
    const baseMs = Date.parse("2026-12-24T12:00:00Z");
    const capturedAt = "2026-12-24T12:00:00Z";
    const good = {
      capturedAt,
      engines: [
        {
          engine: "agy" as const,
          capturedAt,
          enabled: true,
          available: true,
          loginRequired: false,
          displayName: "Antigravity CLI",
          version: "1.6.5",
          accountType: "antigravity",
          warnings: [],
          fromCache: false,
          quotas: [
            { label: "Gemini · 5h", remainingPercent: 80, resetsAt: "2026-12-24T12:05:00Z" },
            { label: "Gemini · 7d", remainingPercent: 92, resetsAt: "2026-12-30T12:00:00Z" },
          ],
        },
      ],
    };

    const transientEmpty = {
      capturedAt: "2026-12-24T12:10:00Z",
      engines: [
        {
          ...good.engines[0]!,
          capturedAt: "2026-12-24T12:10:00Z",
          quotas: [],
          warnings: ["Error: Eligibility check failed"],
        },
      ],
    };

    const preserved = mergeQuotaSnapshots(good, transientEmpty, baseMs + 10 * 60_000);
    expect(preserved.engines[0]?.fromCache).toBe(true);
    expect(preserved.engines[0]?.capturedAt).toBe(capturedAt);
    expect(preserved.engines[0]?.quotas.map((q) => q.label)).toEqual(["Gemini · 7d"]);
    expect(preserved.engines[0]?.warnings).toEqual(["Error: Eligibility check failed"]);

    const expired = mergeQuotaSnapshots(good, transientEmpty, baseMs + 31 * 60_000);
    expect(expired.engines[0]?.quotas).toEqual([]);
  });

  it("synchronizes Vue reactive quotas, overview and pool selection across peer instances without self-echo", async () => {
    const receivedByB: {
      overview?: DesktopAiUsageOverview;
      pool?: { engine: string; fullLabel: string };
      quotas?: DesktopAiCliQuotasResponse;
    } = {};
    let selfEchoCount = 0;

    const peerA = createUsageLiveSync({
      onQuotas: () => {
        selfEchoCount += 1;
      },
    });
    const peerB = createUsageLiveSync({
      onOverview: (overview) => {
        receivedByB.overview = overview;
      },
      onQuotas: (quotas) => {
        receivedByB.quotas = quotas;
      },
      onPoolSelect: (engine, fullLabel) => {
        receivedByB.pool = { engine, fullLabel };
      },
    });

    try {
      const reactiveQuotas = reactive<DesktopAiCliQuotasResponse>({
        capturedAt: "2026-12-24T12:00:00Z",
        engines: [
          {
            engine: "agy",
            displayName: "Antigravity CLI",
            enabled: true,
            available: true,
            version: "1.9.2",
            accountType: "Team",
            loginRequired: false,
            capturedAt: "2026-12-24T12:00:00Z",
            fromCache: false,
            warnings: [],
            quotas: [
              {
                label: "Gemini · 周额度",
                remainingPercent: 56.6,
                resetsAt: "2026-12-30T00:00:00Z",
              },
            ],
          },
        ],
      });

      const reactiveOverview = reactive<DesktopAiUsageOverview>({
        id: "overview",
        scope: "actor",
        todayDate: "2026-12-24",
        readableFields: ["costs"],
        today: { costs: [{ currency: "USD", amount: "0.001455" }] },
        allTime: { costs: [{ currency: "USD", amount: "0.001455" }] },
      });

      peerA.publishQuotas(reactiveQuotas);
      peerA.publishOverview(reactiveOverview);
      peerA.publishPoolSelect("agy", "Gemini · 周额度");

      await new Promise((resolve) => setTimeout(resolve, 25));

      expect(selfEchoCount).toBe(0);
      expect(receivedByB.quotas?.engines[0]?.quotas[0]?.remainingPercent).toBe(56.6);
      expect(receivedByB.overview?.today?.costs?.[0]?.amount).toBe("0.001455");
      expect(receivedByB.pool).toEqual({ engine: "agy", fullLabel: "Gemini · 周额度" });
    } finally {
      peerA.close();
      peerB.close();
    }
  });
});
