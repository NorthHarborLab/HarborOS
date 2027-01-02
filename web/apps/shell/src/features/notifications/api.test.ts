import { afterEach, describe, expect, it, vi } from "vitest";
import { notificationApi, parseSseChunk } from "./api";

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("MistyBerry notificationApi", () => {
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
                body: "MistyBerry started",
                isRead: false,
                createdAtMs: 1_700_000_000_000,
              },
            ],
          });
        }
        throw new Error(`Unexpected: ${path}`);
      }),
    );

    const page = await notificationApi.list("");
    expect(page.items).toHaveLength(1);
    expect(page.items[0]?.title).toBe("Ready");
    expect(page.summary.inboxUnreadCount).toBe(1);
  });

  it("checks module ownership for the entire batch before a read receipt", async () => {
    const fetch = vi.fn(async () =>
      Response.json({
        items: [
          { id: "1", source: "first" },
          { id: "2", source: "second" },
        ],
      }),
    );
    vi.stubGlobal("fetch", fetch);
    await expect(notificationApi.markRead("first", ["1", "2"])).rejects.toMatchObject({
      code: "FORBIDDEN",
    });
    await expect(notificationApi.markRead("first", [])).rejects.toMatchObject({
      code: "FORBIDDEN",
    });
    expect(fetch).toHaveBeenCalledTimes(2);
    await notificationApi.markRead("first", ["1"]);
    expect(fetch).toHaveBeenNthCalledWith(
      4,
      "/api/desktop/inbox/1/read",
      expect.objectContaining({ method: "POST" }),
    );
    expect((await notificationApi.list("inbox")).items).toHaveLength(0);
  });
});
