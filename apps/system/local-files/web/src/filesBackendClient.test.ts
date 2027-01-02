import { describe, expect, it, vi } from "vitest";
import { createFilesHostClient } from "./filesBackendClient";

const sdk = vi.hoisted(() => ({
  appBackend: {
    request: vi.fn(async () => ({ status: 200, bodyText: '{"ticket":"file-key"}' })),
    createStreamTicket: vi.fn(async ({ path }: { path: string }) => ({
      directUrl: "https://test.invalid" + path,
    })),
  },
  ready: vi.fn(async () => ({ params: { intent: "reveal-path", payload: { path: "/first" } } })),
  onWindowOpened: vi.fn<(listener: (params: unknown) => void) => ReturnType<typeof vi.fn>>(() =>
    vi.fn(),
  ),
  intents: {
    onReceive: vi.fn<(listener: (intent: unknown) => void) => ReturnType<typeof vi.fn>>(() =>
      vi.fn(),
    ),
  },
  window: {},
  fileHandlers: {},
  sudo: {},
  tasks: {},
  clipboard: {},
}));

vi.mock("@mistyberry/desktop-sdk", () => ({ createDesktopClient: () => sdk }));

describe("MistyBerry File backend", () => {
  it("sends only the bytes in the chunk view and encodes session ids", async () => {
    const api = createFilesHostClient().storageAdmin;
    await api.localUploadPart("a/b", 3, new Uint8Array([1, 0, 255, 3]).subarray(1, 3));
    expect(sdk.appBackend.request).toHaveBeenLastCalledWith(
      expect.objectContaining({
        method: "PUT",
        path: "/uploads/a%2Fb/parts/3",
        body: { dataBase64: "AP8=" },
      }),
    );
  });
  it("exchanges each file ticket for a direct URL", async () => {
    const api = createFilesHostClient().storageAdmin;
    expect((await api.localCreateDownloadTicket(["/f"])).downloadUrl).toBe(
      "https://test.invalid/download/file-key",
    );
    expect((await api.localCreateMediaTicket("/f", true)).url).toBe(
      "https://test.invalid/media/file-key",
    );
    expect(sdk.appBackend.request).toHaveBeenLastCalledWith(
      expect.objectContaining({
        path: "/media-tickets",
        method: "POST",
        body: { path: "/f", sudo: true },
      }),
    );
  });
  it("keeps desktop services and subscribes to both launch channels", async () => {
    const client = createFilesHostClient();
    for (const key of [
      "intents",
      "window",
      "fileHandlers",
      "sudo",
      "tasks",
      "clipboard",
    ] as const) {
      expect(client[key]).toBe(sdk[key]);
    }
    expect((await client.ready()).params?.path).toBe("/first");
    const seen = vi.fn();
    const stop = client.onWindowOpened(seen);
    sdk.onWindowOpened.mock.calls[0]![0]({ intent: "reveal-path", path: "/second" });
    sdk.intents.onReceive.mock.calls[0]![0]({ intent: "reveal-path", payload: { path: "/third" } });
    sdk.intents.onReceive.mock.calls[0]![0]({ intent: "other" });
    expect(seen.mock.calls.map(([p]) => p.path)).toEqual(["/second", "/third"]);
    const review = { intent: "review-files", payload: { action: "restore", files: [] } };
    sdk.intents.onReceive.mock.calls[0]![0](review);
    expect(seen).toHaveBeenLastCalledWith(review);
    stop();
    expect(sdk.onWindowOpened.mock.results[0]!.value).toHaveBeenCalledOnce();
    expect(sdk.intents.onReceive.mock.results[0]!.value).toHaveBeenCalledOnce();
  });
  it("redeems an opaque file reference in Files and never falls back to a supplied path", async () => {
    const client = createFilesHostClient();
    const observe = vi.fn();
    const stop = client.onWindowOpened(observe);
    const receive = sdk.intents.onReceive.mock.calls.at(-1)![0];
    const reference = "a".repeat(32);
    const request = { intent: "reveal-path", payload: { reference, path: "/injected" } };
    sdk.appBackend.request.mockResolvedValueOnce({ status: 200, bodyText: '{"path":"/resolved"}' });
    receive(request);
    await vi.waitFor(() =>
      expect(observe).toHaveBeenCalledWith({ intent: "reveal-path", path: "/resolved" }),
    );
    expect(sdk.appBackend.request).toHaveBeenLastCalledWith(
      expect.objectContaining({ path: "/discovery/reveal", method: "POST", body: { reference } }),
    );
    receive({ intent: "reveal-path", payload: { reference: "bad", path: "/injected" } });
    expect(observe).toHaveBeenCalledTimes(1);
    stop();
  });
  it("preserves backend status and code for sudo retries", async () => {
    sdk.appBackend.request.mockResolvedValueOnce({
      status: 403,
      bodyText: '{"code":"sudo_elevation_required","message":"Sudo"}',
    });
    await expect(createFilesHostClient().storageAdmin.localPlaces(true)).rejects.toMatchObject({
      status: 403,
      code: "sudo_elevation_required",
    });
  });
});
