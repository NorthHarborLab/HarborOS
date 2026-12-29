import type {
  BrowserMouseButton,
  BrowserSession,
  BrowserStreamClientMessage,
  MindCursorOverlayState,
} from "./types";
import {
  buildImeStreamMessage,
  buildKeyStreamMessage,
  buildMouseStreamMessage,
  buildViewportStreamMessage,
  detectImageMimeType,
  encodeCdpModifiers,
  mapClientPointToRemoteViewport,
  mapMouseButton,
  parseStreamTextFrame,
  type BoundingBoxLike,
  type KeyEventLike,
  type ModifierKeysLike,
} from "./viewportProtocol";

export interface WebSocketLike {
  binaryType: BinaryType;
  readonly readyState: number;
  onopen: ((ev: Event) => unknown) | null;
  onmessage: ((ev: MessageEvent) => unknown) | null;
  onerror: ((ev: Event) => unknown) | null;
  onclose: ((ev: CloseEvent) => unknown) | null;
  send(data: string): void;
  close(): void;
}

export interface ImageBitmapCloseable {
  readonly width: number;
  readonly height: number;
  close(): void;
}

export interface FallbackImageLike {
  onload: ((ev?: unknown) => unknown) | null;
  onerror: ((ev?: unknown) => unknown) | null;
  src: string;
}

export interface ResizeObserverLike {
  observe(target: Element): void;
  disconnect(): void;
}

export interface PointerEventLike extends ModifierKeysLike {
  clientX: number;
  clientY: number;
  button: number;
  buttons: number;
  detail: number;
}

export interface WheelEventLike extends ModifierKeysLike {
  clientX: number;
  clientY: number;
  deltaX: number;
  deltaY: number;
  preventDefault?: () => void;
}

export interface ViewportControllerCallbacks {
  onConnectionStateChange?: (state: "connecting" | "connected" | "disconnected") => void;
  onLoadingStart?: () => () => void;
  onLoadingReset?: () => void;
  onSessionUpdated?: (session: BrowserSession) => void;
  onMindCursorChange?: (cursor: MindCursorOverlayState | null) => void;
  onStreamError?: (payload: { code: string; message: string }) => void;
  onAutoTakeover?: () => void;
  onFrameReady?: (source: ImageBitmapCloseable | FallbackImageLike) => void;
  onFrameCleared?: () => void;
}

export interface ViewportControllerDependencies {
  createStreamTicket: (sessionId: string) => Promise<{ wsUrl: string; directUrl: string }>;
  getSession: () => BrowserSession;
  getStageBounds: () => BoundingBoxLike | null;
  callbacks?: ViewportControllerCallbacks;
  webSocketFactory?: (url: string) => WebSocketLike;
  createImageBitmapFn?: ((blob: Blob) => Promise<ImageBitmapCloseable>) | null;
  urlApi?: {
    createObjectURL(blob: Blob): string;
    revokeObjectURL(url: string): void;
  } | null;
  imageFactory?: (() => FallbackImageLike) | null;
  requestAnimationFrameFn?: ((cb: () => void) => number) | null;
  cancelAnimationFrameFn?: ((id: number) => void) | null;
  mindCursorTtlMs?: number;
}

export interface ViewportSessionController {
  connect(sessionId: string): Promise<void>;
  cleanupStream(): void;
  dispose(): void;
  send(message: BrowserStreamClientMessage): void;
  handlePointerDown(event: PointerEventLike): { localX: number; localY: number } | null;
  handlePointerUp(event: PointerEventLike): void;
  handlePointerMove(event: PointerEventLike): void;
  handleWheel(event: WheelEventLike): void;
  handleCompositionStart(): void;
  handleCompositionEnd(committedText: string): void;
  handleKeyDown(event: KeyEventLike & { preventDefault?: () => void }): boolean;
  handleKeyUp(event: KeyEventLike): void;
  handleFallbackInput(pendingText: string): void;
  readonly isComposing: () => boolean;
}

export function createViewportSessionController(
  deps: ViewportControllerDependencies,
): ViewportSessionController {
  const callbacks = deps.callbacks ?? {};
  const createSocket =
    deps.webSocketFactory ?? ((url: string) => new WebSocket(url) as unknown as WebSocketLike);
  const bitmapFn =
    deps.createImageBitmapFn !== undefined
      ? deps.createImageBitmapFn
      : typeof createImageBitmap === "function"
        ? (blob: Blob) => createImageBitmap(blob)
        : null;
  const urlApi =
    deps.urlApi !== undefined
      ? deps.urlApi
      : typeof URL !== "undefined" &&
          typeof URL.createObjectURL === "function" &&
          typeof URL.revokeObjectURL === "function"
        ? {
            createObjectURL: (blob: Blob) => URL.createObjectURL(blob),
            revokeObjectURL: (u: string) => URL.revokeObjectURL(u),
          }
        : null;
  const imageFactory: (() => FallbackImageLike) | null =
    deps.imageFactory !== undefined
      ? deps.imageFactory
      : typeof Image !== "undefined"
        ? () => new Image() as unknown as FallbackImageLike
        : null;
  const raf =
    deps.requestAnimationFrameFn !== undefined
      ? deps.requestAnimationFrameFn
      : typeof requestAnimationFrame === "function"
        ? (cb: () => void) => requestAnimationFrame(cb)
        : null;
  const caf =
    deps.cancelAnimationFrameFn !== undefined
      ? deps.cancelAnimationFrameFn
      : typeof cancelAnimationFrame === "function"
        ? (id: number) => cancelAnimationFrame(id)
        : null;
  const cursorTtlMs = deps.mindCursorTtlMs ?? 6000;

  let connectGeneration = 0;
  let activeSocket: WebSocketLike | null = null;
  let connectionState: "connecting" | "connected" | "disconnected" = "disconnected";
  let currentBitmap: ImageBitmapCloseable | null = null;
  let pendingMoveFrame: number | null = null;
  let queuedMoveMessage: BrowserStreamClientMessage | null = null;
  let mindCursorExpiryTimer: ReturnType<typeof setTimeout> | null = null;
  let currentCursor: MindCursorOverlayState | null = null;
  let imeComposing = false;
  let handledPrintableInKeydown = false;
  let disposed = false;
  const activeObjectUrls = new Set<string>();

  function setConnectionState(next: "connecting" | "connected" | "disconnected"): void {
    connectionState = next;
    callbacks.onConnectionStateChange?.(next);
  }

  function revokeAllObjectUrls(): void {
    if (urlApi) {
      for (const objectUrl of activeObjectUrls) {
        urlApi.revokeObjectURL(objectUrl);
      }
    }
    activeObjectUrls.clear();
  }

  function clearRenderedImages(): void {
    if (currentBitmap) {
      try {
        currentBitmap.close();
      } catch {
        // Ignore duplicate close error.
      }
      currentBitmap = null;
    }
    revokeAllObjectUrls();
    callbacks.onFrameCleared?.();
  }

  function send(payload: BrowserStreamClientMessage): void {
    if (!activeSocket || activeSocket.readyState !== 1) {
      return;
    }
    try {
      activeSocket.send(JSON.stringify(payload));
    } catch {
      // Ignore send errors if socket closed mid-turn.
    }
  }

  function scheduleMindCursorExpiry(): void {
    if (mindCursorExpiryTimer !== null) {
      clearTimeout(mindCursorExpiryTimer);
    }
    mindCursorExpiryTimer = setTimeout(() => {
      mindCursorExpiryTimer = null;
      if (currentCursor) {
        currentCursor = { ...currentCursor, active: false };
        callbacks.onMindCursorChange?.(currentCursor);
      }
    }, cursorTtlMs);
  }

  async function renderBinaryFrame(rawBytes: Uint8Array, expectedGen: number): Promise<void> {
    if (disposed || expectedGen !== connectGeneration || rawBytes.byteLength === 0) {
      return;
    }
    const mime = detectImageMimeType(rawBytes);
    const copy = new Uint8Array(rawBytes.byteLength);
    copy.set(rawBytes);
    const blob = new Blob([copy], { type: mime });

    if (bitmapFn) {
      try {
        const nextBitmap = await bitmapFn(blob);
        if (disposed || expectedGen !== connectGeneration) {
          nextBitmap.close();
          return;
        }
        if (currentBitmap) {
          try {
            currentBitmap.close();
          } catch {
            // Ignore close errors on replaced frame.
          }
        }
        currentBitmap = nextBitmap;
        callbacks.onFrameReady?.(nextBitmap);
        return;
      } catch {
        // Fall back to ObjectURL + Image below.
      }
    }

    if (urlApi && imageFactory) {
      const objectUrl = urlApi.createObjectURL(blob);
      activeObjectUrls.add(objectUrl);
      const img = imageFactory();
      img.onload = () => {
        urlApi.revokeObjectURL(objectUrl);
        activeObjectUrls.delete(objectUrl);
        if (disposed || expectedGen !== connectGeneration) {
          return;
        }
        if (currentBitmap) {
          currentBitmap.close();
          currentBitmap = null;
        }
        callbacks.onFrameReady?.(img);
      };
      img.onerror = () => {
        urlApi.revokeObjectURL(objectUrl);
        activeObjectUrls.delete(objectUrl);
      };
      img.src = objectUrl;
    }
  }

  function cleanupStream(): void {
    connectGeneration += 1;
    callbacks.onLoadingReset?.();
    imeComposing = false;
    handledPrintableInKeydown = false;
    currentCursor = null;
    callbacks.onMindCursorChange?.(null);

    if (pendingMoveFrame !== null && caf) {
      caf(pendingMoveFrame);
      pendingMoveFrame = null;
    }
    queuedMoveMessage = null;

    if (mindCursorExpiryTimer !== null) {
      clearTimeout(mindCursorExpiryTimer);
      mindCursorExpiryTimer = null;
    }

    if (activeSocket) {
      const socket = activeSocket;
      activeSocket = null;
      socket.onopen = null;
      socket.onmessage = null;
      socket.onerror = null;
      socket.onclose = null;
      try {
        socket.close();
      } catch {
        // Ignore close errors on teardown.
      }
    }

    clearRenderedImages();
  }

  async function connect(sessionId: string): Promise<void> {
    cleanupStream();
    if (disposed || !sessionId) {
      setConnectionState("disconnected");
      return;
    }

    const expectedGen = connectGeneration;
    setConnectionState("connecting");
    const releaseLoading = callbacks.onLoadingStart?.() ?? (() => undefined);

    try {
      const ticket = await deps.createStreamTicket(sessionId);
      if (disposed || expectedGen !== connectGeneration) {
        releaseLoading();
        return;
      }

      const socket = createSocket(ticket.wsUrl);
      socket.binaryType = "arraybuffer";
      activeSocket = socket;

      socket.onopen = () => {
        if (disposed || expectedGen !== connectGeneration) {
          return;
        }
        releaseLoading();
        setConnectionState("connected");
        const session = deps.getSession();
        send(buildViewportStreamMessage(session.viewportWidth, session.viewportHeight));
      };

      socket.onmessage = (event: MessageEvent) => {
        if (disposed || expectedGen !== connectGeneration) {
          return;
        }
        if (typeof event.data === "string") {
          const parsed = parseStreamTextFrame(event.data);
          if (!parsed) {
            return;
          }
          if (parsed.type === "session") {
            callbacks.onSessionUpdated?.(parsed.session);
          } else if (parsed.type === "mind_cursor") {
            currentCursor = {
              x: parsed.x,
              y: parsed.y,
              label: parsed.label,
              active: parsed.active,
              updatedAtMs: Date.now(),
            };
            callbacks.onMindCursorChange?.(currentCursor);
            if (parsed.active) {
              scheduleMindCursorExpiry();
            }
          } else if (parsed.type === "error") {
            callbacks.onStreamError?.({ code: parsed.code, message: parsed.message });
          }
          return;
        }
        if (event.data instanceof ArrayBuffer) {
          void renderBinaryFrame(new Uint8Array(event.data), expectedGen);
          return;
        }
        if (ArrayBuffer.isView(event.data)) {
          const view = event.data as ArrayBufferView;
          void renderBinaryFrame(
            new Uint8Array(view.buffer, view.byteOffset, view.byteLength),
            expectedGen,
          );
          return;
        }
        if (typeof Blob !== "undefined" && event.data instanceof Blob) {
          void event.data.arrayBuffer().then((buf) => {
            void renderBinaryFrame(new Uint8Array(buf), expectedGen);
          });
        }
      };

      socket.onerror = () => {
        if (expectedGen === connectGeneration) {
          releaseLoading();
        }
      };

      socket.onclose = () => {
        if (expectedGen !== connectGeneration) {
          return;
        }
        releaseLoading();
        activeSocket = null;
        setConnectionState("disconnected");
      };
    } catch {
      releaseLoading();
      if (!disposed && expectedGen === connectGeneration) {
        setConnectionState("disconnected");
      }
    }
  }

  function resolvePointer(event: { clientX: number; clientY: number }) {
    const bounds = deps.getStageBounds();
    if (!bounds) {
      return null;
    }
    const session = deps.getSession();
    const remote = mapClientPointToRemoteViewport(
      event.clientX,
      event.clientY,
      bounds,
      session.viewportWidth,
      session.viewportHeight,
    );
    return {
      remote,
      localX: event.clientX - bounds.left,
      localY: event.clientY - bounds.top,
    };
  }

  function handlePointerDown(event: PointerEventLike): { localX: number; localY: number } | null {
    const mapped = resolvePointer(event);
    if (!mapped) {
      return null;
    }
    const session = deps.getSession();
    if (session.mindActive && !session.takeoverActive) {
      callbacks.onAutoTakeover?.();
    }
    send(
      buildMouseStreamMessage("mousePressed", mapped.remote, {
        button: mapMouseButton(event.button),
        clickCount: event.detail >= 2 ? 2 : 1,
        modifiers: encodeCdpModifiers(event),
      }),
    );
    return { localX: mapped.localX, localY: mapped.localY };
  }

  function handlePointerUp(event: PointerEventLike): void {
    const mapped = resolvePointer(event);
    if (!mapped) {
      return;
    }
    send(
      buildMouseStreamMessage("mouseReleased", mapped.remote, {
        button: mapMouseButton(event.button),
        clickCount: event.detail >= 2 ? 2 : 1,
        modifiers: encodeCdpModifiers(event),
      }),
    );
  }

  function handlePointerMove(event: PointerEventLike): void {
    if (connectionState !== "connected") {
      return;
    }
    const mapped = resolvePointer(event);
    if (!mapped) {
      return;
    }
    const button: BrowserMouseButton =
      (event.buttons & 1) !== 0
        ? "left"
        : (event.buttons & 4) !== 0
          ? "middle"
          : (event.buttons & 2) !== 0
            ? "right"
            : "none";
    queuedMoveMessage = buildMouseStreamMessage("mouseMoved", mapped.remote, {
      button,
      clickCount: 0,
      modifiers: encodeCdpModifiers(event),
    });
    if (pendingMoveFrame !== null) {
      return;
    }
    if (raf) {
      pendingMoveFrame = raf(() => {
        pendingMoveFrame = null;
        if (queuedMoveMessage) {
          send(queuedMoveMessage);
          queuedMoveMessage = null;
        }
      });
    } else if (queuedMoveMessage) {
      send(queuedMoveMessage);
      queuedMoveMessage = null;
    }
  }

  function handleWheel(event: WheelEventLike): void {
    if (connectionState !== "connected") {
      return;
    }
    const mapped = resolvePointer(event);
    if (!mapped) {
      return;
    }
    event.preventDefault?.();
    send(
      buildMouseStreamMessage("mouseWheel", mapped.remote, {
        button: "none",
        clickCount: 0,
        deltaX: event.deltaX,
        deltaY: event.deltaY,
        modifiers: encodeCdpModifiers(event),
      }),
    );
  }

  function handleCompositionStart(): void {
    imeComposing = true;
  }

  function handleCompositionEnd(committedText: string): void {
    imeComposing = false;
    const msg = buildImeStreamMessage(committedText);
    if (msg) {
      send(msg);
    }
  }

  function handleKeyDown(event: KeyEventLike & { preventDefault?: () => void }): boolean {
    handledPrintableInKeydown = false;
    const msg = buildKeyStreamMessage("keyDown", event, imeComposing);
    if (!msg) {
      return false;
    }
    if (
      event.key === "Tab" ||
      event.key === "Backspace" ||
      event.key.startsWith("Arrow") ||
      event.key === " " ||
      event.key === "PageUp" ||
      event.key === "PageDown"
    ) {
      event.preventDefault?.();
    }
    if (msg.text) {
      handledPrintableInKeydown = true;
    }
    send(msg);
    return true;
  }

  function handleKeyUp(event: KeyEventLike): void {
    const msg = buildKeyStreamMessage("keyUp", event, imeComposing);
    if (msg) {
      send(msg);
    }
  }

  function handleFallbackInput(pendingText: string): void {
    if (imeComposing) {
      return;
    }
    if (!handledPrintableInKeydown && pendingText) {
      const msg = buildImeStreamMessage(pendingText);
      if (msg) {
        send(msg);
      }
    }
    handledPrintableInKeydown = false;
  }

  function dispose(): void {
    if (disposed) {
      return;
    }
    disposed = true;
    cleanupStream();
  }

  return {
    connect,
    cleanupStream,
    dispose,
    send,
    handlePointerDown,
    handlePointerUp,
    handlePointerMove,
    handleWheel,
    handleCompositionStart,
    handleCompositionEnd,
    handleKeyDown,
    handleKeyUp,
    handleFallbackInput,
    isComposing: () => imeComposing,
  };
}
