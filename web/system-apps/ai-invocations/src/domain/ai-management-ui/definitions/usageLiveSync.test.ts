import type { DesktopAiCliQuotasResponse, DesktopAiUsageOverview } from "@mistyberry/desktop-sdk";
import { reactive } from "vue";
import { describe, expect, it } from "vitest";
import { createUsageLiveSync } from "./usageLiveSync";

describe("createUsageLiveSync", () => {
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
