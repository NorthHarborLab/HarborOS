import { describe, expect, it, vi } from "vitest";
import type { BrowserSession } from "../types";
import {
  createViewportSessionController,
  type ImageBitmapCloseable,
  type WebSocketLike,
} from "../viewportController";
import {
  buildImeStreamMessage,
  buildKeyStreamMessage,
  computeViewportContainRect,
  detectImageMimeType,
  mapClientPointToRemoteViewport,
  mapRemotePointToCanvasOverlay,
} from "../viewportProtocol";

class FakeWebSocket implements WebSocketLike {
  readonly url: string;
  binaryType: BinaryType = "blob";
  readyState = 0;
  onopen: ((ev: Event) => unknown) | null = null;
  onmessage: ((ev: MessageEvent) => unknown) | null = null;
  onerror: ((ev: Event) => unknown) | null = null;
  onclose: ((ev: CloseEvent) => unknown) | null = null;
  readonly sent: string[] = [];
  closedCount = 0;

  constructor(url: string) {
    this.url = url;
  }

  open(): void {
    this.readyState = 1;
    this.onopen?.(new Event("open"));
  }

  receiveText(payload: unknown): void {
    const raw = typeof payload === "string" ? payload : JSON.stringify(payload);
    this.onmessage?.({ data: raw } as MessageEvent);
  }

  receiveBinary(bytes: Uint8Array): void {
    const copy = new Uint8Array(bytes.byteLength);
    copy.set(bytes);
    this.onmessage?.({ data: copy.buffer } as MessageEvent);
  }

  send(data: string): void {
    this.sent.push(data);
  }

  close(): void {
    this.closedCount += 1;
    this.readyState = 3;
  }
}

function makeSession(overrides: Partial<BrowserSession> = {}): BrowserSession {
  return {
    id: "sess-1",
    profileId: "prof-1",
    profileName: "Public Ephemeral",
    profileKind: "anonymous",
    status: "running",
    activeTabId: "tab-1",
    currentUrl: "https://example.com/",
    title: "Example",
    canGoBack: false,
    canGoForward: false,
    tabs: [{ id: "tab-1", title: "Example", url: "https://example.com/", active: true }],
    takeoverActive: false,
    takeoverReason: null,
    mindActive: false,
    mindSummary: null,
    viewportWidth: 1280,
    viewportHeight: 720,
    createdAt: "2026-12-29T00:00:00Z",
    lastActiveAt: "2026-12-29T00:00:00Z",
    ...overrides,
  };
}

describe("Viewport coordinate mapping, binary frames, Chinese IME, and deterministic cleanup", () => {
  it("maps client coordinates accurately across letterboxed and pillarboxed remote viewports", () => {
    // 1280x820 container holding a 1280x720 (16:9) viewport -> 50px top & bottom letterbox bars
    const contain = computeViewportContainRect(1280, 820, 1280, 720);
    expect(contain.drawWidth).toBe(1280);
    expect(contain.drawHeight).toBe(720);
    expect(contain.offsetX).toBe(0);
    expect(contain.offsetY).toBe(50);

    const centerPoint = mapClientPointToRemoteViewport(
      740,
      430,
      { left: 100, top: 20, width: 1280, height: 820 },
      1280,
      720,
    );
    expect(centerPoint).toEqual({ x: 640, y: 360, inside: true });

    // Clicking above the letterbox clamps cleanly to y=0 and marks inside=false
    const letterboxClick = mapClientPointToRemoteViewport(
      200,
      30,
      { left: 100, top: 20, width: 1280, height: 820 },
      1280,
      720,
    );
    expect(letterboxClick).toEqual({ x: 100, y: 0, inside: false });

    // Reverse overlay positioning for Mind's cursor matches contain geometry
    const overlayPos = mapRemotePointToCanvasOverlay(640, 360, 1280, 820, 1280, 720);
    expect(overlayPos).toEqual({ leftPx: 640, topPx: 410 });
  });

  it("detects PNG, WebP, and JPEG binary frame headers and suppresses raw keystrokes during IME composition", () => {
    expect(detectImageMimeType(new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d]))).toBe("image/png");
    expect(detectImageMimeType(new Uint8Array([0xff, 0xd8, 0xff, 0xe0]))).toBe("image/jpeg");
    expect(
      detectImageMimeType(
        new Uint8Array([0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50]),
      ),
    ).toBe("image/webp");

    // Raw keys suppressed during IME composition or Process (229) key
    expect(
      buildKeyStreamMessage("keyDown", { key: "n", code: "KeyN", keyCode: 78 }, true),
    ).toBeNull();
    expect(
      buildKeyStreamMessage("keyDown", { key: "Process", code: "KeyN", keyCode: 229 }, false),
    ).toBeNull();

    // Printable ASCII outside composition includes text & modifier bitmask
    const keyMsg = buildKeyStreamMessage(
      "keyDown",
      { key: "A", code: "KeyA", shiftKey: true },
      false,
    );
    expect(keyMsg).toMatchObject({
      type: "key",
      eventType: "keyDown",
      key: "A",
      code: "KeyA",
      text: "A",
      modifiers: 8,
    });

    expect(buildImeStreamMessage("中文输入法协同测试")).toEqual({
      type: "ime",
      text: "中文输入法协同测试",
    });
  });

  it("streams mouse, wheel, keyboard, Chinese IME, auto-takeover on Mind active click, and cleans up WebSocket + ImageBitmap on session switch & dispose", async () => {
    const sockets: FakeWebSocket[] = [];
    const closedBitmaps: number[] = [];
    let nextBitmapId = 0;
    let currentSession = makeSession({ mindActive: true, takeoverActive: false });
    let autoTakeoverCount = 0;
    let lastCursorLabel = "";
    const rafCallbacks: Array<() => void> = [];

    const controller = createViewportSessionController({
      createStreamTicket: vi.fn(async (sid: string) => ({
        wsUrl: `ws://127.0.0.1:81/stream/${sid}`,
        directUrl: `http://127.0.0.1:81/stream/${sid}`,
      })),
      getSession: () => currentSession,
      getStageBounds: () => ({ left: 0, top: 0, width: 640, height: 360 }),
      webSocketFactory: (url) => {
        const ws = new FakeWebSocket(url);
        sockets.push(ws);
        return ws;
      },
      createImageBitmapFn: async (): Promise<ImageBitmapCloseable> => {
        const id = ++nextBitmapId;
        return {
          width: 1280,
          height: 720,
          close: () => {
            closedBitmaps.push(id);
          },
        };
      },
      requestAnimationFrameFn: (cb) => {
        rafCallbacks.push(cb);
        return rafCallbacks.length;
      },
      cancelAnimationFrameFn: () => {
        rafCallbacks.length = 0;
      },
      callbacks: {
        onAutoTakeover: () => {
          autoTakeoverCount += 1;
        },
        onMindCursorChange: (cursor) => {
          lastCursorLabel = cursor?.label ?? "";
        },
      },
    });

    await controller.connect("sess-1");
    expect(sockets).toHaveLength(1);
    const ws1 = sockets[0]!;
    expect(ws1.binaryType).toBe("arraybuffer");
    ws1.open();

    // Initial viewport handshake sent on open
    expect(JSON.parse(ws1.sent[0]!)).toEqual({
      type: "viewport",
      width: 1280,
      height: 720,
    });

    // Incoming mind_cursor frame updates overlay
    ws1.receiveText({
      type: "mind_cursor",
      x: 320,
      y: 180,
      label: "Clicking Search",
      active: true,
    });
    expect(lastCursorLabel).toBe("Clicking Search");

    // Incoming binary frames close superseded ImageBitmap immediately
    ws1.receiveBinary(new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 1, 2, 3]));
    await Promise.resolve();
    ws1.receiveBinary(new Uint8Array([0x89, 0x50, 0x4e, 0x47, 4, 5, 6]));
    await Promise.resolve();
    expect(closedBitmaps).toEqual([1]);

    // Human clicks at (320, 180) inside 640x360 stage -> maps to (640, 360) in 1280x720 AND triggers auto-takeover!
    controller.handlePointerDown({
      clientX: 320,
      clientY: 180,
      button: 0,
      buttons: 1,
      detail: 1,
    });
    expect(autoTakeoverCount).toBe(1);
    expect(JSON.parse(ws1.sent[1]!)).toMatchObject({
      type: "mouse",
      eventType: "mousePressed",
      x: 640,
      y: 360,
      button: "left",
      clickCount: 1,
    });

    // High-frequency pointermove events coalesce to single frame send
    controller.handlePointerMove({ clientX: 100, clientY: 90, button: 0, buttons: 0, detail: 0 });
    controller.handlePointerMove({ clientX: 160, clientY: 90, button: 0, buttons: 0, detail: 0 });
    expect(rafCallbacks).toHaveLength(1);
    rafCallbacks.shift()?.();
    expect(JSON.parse(ws1.sent[2]!)).toMatchObject({
      type: "mouse",
      eventType: "mouseMoved",
      x: 320,
      y: 180,
    });

    // Full Chinese IME composition flow
    controller.handleCompositionStart();
    expect(controller.isComposing()).toBe(true);
    expect(controller.handleKeyDown({ key: "n", code: "KeyN", keyCode: 229 })).toBe(false);
    controller.handleCompositionEnd("你好 Harbor 隐私幕布");
    expect(controller.isComposing()).toBe(false);
    expect(JSON.parse(ws1.sent[3]!)).toEqual({
      type: "ime",
      text: "你好 Harbor 隐私幕布",
    });

    // Switching sessions closes ws1 and closes active ImageBitmap #2
    currentSession = makeSession({ id: "sess-2", mindActive: false });
    await controller.connect("sess-2");
    expect(ws1.closedCount).toBe(1);
    expect(closedBitmaps).toEqual([1, 2]);

    const ws2 = sockets[1]!;
    ws2.open();
    ws2.receiveBinary(new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 9]));
    await Promise.resolve();

    // Disposing on unmount closes ws2 and active ImageBitmap #3
    controller.dispose();
    expect(ws2.closedCount).toBe(1);
    expect(closedBitmaps).toEqual([1, 2, 3]);
  });

  it("revokes fallback ObjectURLs and discards stale stream tickets if session switches mid-handshake", async () => {
    const createdUrls: string[] = [];
    const revokedUrls: string[] = [];
    let resolveFirstTicket: ((val: { wsUrl: string; directUrl: string }) => void) | undefined;
    const sockets: FakeWebSocket[] = [];

    const controller = createViewportSessionController({
      createStreamTicket: (sid) => {
        if (sid === "sess-slow") {
          return new Promise((resolve) => {
            resolveFirstTicket = resolve;
          });
        }
        return Promise.resolve({
          wsUrl: `ws://127.0.0.1:81/stream/${sid}`,
          directUrl: `http://127.0.0.1:81/stream/${sid}`,
        });
      },
      getSession: () => makeSession({ id: "sess-fast" }),
      getStageBounds: () => ({ left: 0, top: 0, width: 1280, height: 720 }),
      webSocketFactory: (url) => {
        const ws = new FakeWebSocket(url);
        sockets.push(ws);
        return ws;
      },
      createImageBitmapFn: null,
      urlApi: {
        createObjectURL: () => {
          const u = `blob:preview/${createdUrls.length + 1}`;
          createdUrls.push(u);
          return u;
        },
        revokeObjectURL: (u) => {
          revokedUrls.push(u);
        },
      },
      imageFactory: () => ({
        onload: null,
        onerror: null,
        src: "",
      }),
    });

    const slowPromise = controller.connect("sess-slow");
    await controller.connect("sess-fast");
    resolveFirstTicket?.({
      wsUrl: "ws://127.0.0.1:81/stream/sess-slow",
      directUrl: "http://127.0.0.1:81/stream/sess-slow",
    });
    await slowPromise;

    // Only sess-fast opened a WebSocket; stale sess-slow ticket was discarded!
    expect(sockets.map((s) => s.url)).toEqual(["ws://127.0.0.1:81/stream/sess-fast"]);

    const ws = sockets[0]!;
    ws.open();
    ws.receiveBinary(new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 1]));
    expect(createdUrls).toEqual(["blob:preview/1"]);

    // Dispose before image onload still revokes pending ObjectURL!
    controller.dispose();
    expect(revokedUrls).toEqual(["blob:preview/1"]);
  });
});
