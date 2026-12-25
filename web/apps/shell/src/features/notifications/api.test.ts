import { afterEach, describe, expect, it, vi } from "vitest";
import { notificationApi, parseSseChunk } from "./api";

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("HarborOS notificationApi", () => {
  it("parses SSE chunks", () => {
    const parsed = parseSseChunk("id: 1\ndata: hello\n\npartial");
    expect(parsed.events).toEqual([{ id: "1", data: "hello" }]);
    expect(parsed.rest).toBe("partial");
  });

  it("reads /api/desktop/inbox and maps summary", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (path: string) => {
        if (path === "/api/desktop/inbox") {
          return Response.json({
            unreadCount: 1,
            items: [
              {
                id: "10",
                severity: "info",
                source: "system",
                title: "Ready",
                body: "HarborOS started",
                isRead: false,
                createdAtMs: 1_700_000_000_000,
              },
            ],
          });
        }
        throw new Error(`Unexpected: ${path}`);
      }),
    );

    const page = await notificationApi.list("inbox");
    expect(page.items).toHaveLength(1);
    expect(page.items[0]?.title).toBe("Ready");
    expect(page.summary.inboxUnreadCount).toBe(1);
  });
});
