import { describe, it, expect, vi } from "vitest";
import { createBrowserApi } from "../api";
import { prepareScreenshot, reviewStatus, type ScoutSource } from "../scout";

describe("Scout Pod", () => {
  it("compares complete digests even if the excerpts match", () => {
    const first = { time: 100, digest: "original", excerpt: "same preview" };
    const record: ScoutSource = {
      id: "id",
      kind: "feed",
      url: "https://public.test/feed",
      remaining: 2,
      intervalMinutes: 60,
      nextAt: 0,
      expiresAt: 300,
      first,
    };
    expect(reviewStatus(record)).toBe("scoutBaseline");
    expect(reviewStatus({ ...record, latest: { ...first, time: 200 } })).toBe("scoutMatching");
    expect(reviewStatus({ ...record, latest: { ...first, time: 200, digest: "changed" } })).toBe(
      "scoutConflict",
    );
  });

  it("only requests the local journal on entry and sends one explicit command per action", async () => {
    const result = { journal: { inbox: [], sources: [] }, session: null };
    const getJson = vi.fn().mockResolvedValue(result);
    const postJson = vi.fn().mockResolvedValue(result);
    const api = createBrowserApi({
      getJson,
      postJson,
      deleteJson: vi.fn(),
      createStreamTicket: vi.fn(),
    });
    await api.scout();
    expect(getJson).toHaveBeenCalledExactlyOnceWith("/scout");
    expect(postJson).not.toHaveBeenCalled();
    const share = { action: "share", kind: "link", text: "https://public.test/selected" } as const;
    await api.scout(share);
    expect(postJson).toHaveBeenCalledExactlyOnceWith("/scout", share);
    expect(getJson).toHaveBeenCalledTimes(1);
  });

  it("rejects active image formats without attempting to decode them", async () => {
    await expect(
      prepareScreenshot(new File(["<svg/>"], "x.svg", { type: "image/svg+xml" })),
    ).rejects.toThrow("unsupported_image");
  });
});
