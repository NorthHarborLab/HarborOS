import { SelkiesAudio } from "./selkiesAudio";
import { StreamMetrics, type StreamSample } from "./streamMetrics";
import { SelkiesVideo } from "./selkiesVideo";
import { VideoReceiver, type VideoCommand } from "./videoReceiver";
import type {
  BrowserMouseButton,
  BrowserSession,
  BrowserStreamClientMessage,
  DesktopWindowAction,
  DesktopGesture,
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
  deltaMode?: number;
  preventDefault?: () => void;
}

export interface ViewportControllerCallbacks {
  onConnectionStateChange?: (state: "connecting" | "connected" | "disconnected") => void;
  onLoadingStart?: () => () => void;
  onLoadingReset?: () => void;
  onDesktopGesture?: (event: DesktopGesture) => void;
  onDesktopWindow?: (action: DesktopWindowAction) => void;
  onSessionUpdated?: (session: BrowserSession) => void;
  onMindCursorChange?: (cursor: MindCursorOverlayState | null) => void;
  onStreamError?: (payload: { code: string; message: string }) => void;
  onAutoTakeover?: () => void;
  onFrameReady?: (source: ImageBitmapCloseable | FallbackImageLike) => void;
  onAudioChange?: (on: boolean, failed: boolean) => void;
  onDesktopVideo?: (frame: VideoFrame) => void;
  onStripe?: (source: ImageBitmapCloseable | FallbackImageLike, y: number) => void;
  onFrameCleared?: () => void;
}

export interface ViewportControllerDependencies {
  createStreamTicket: (sessionId: string) => Promise<{ wsUrl: string; directUrl: string }>;
  getSession: () => BrowserSession;
  getVideoElement?: () => HTMLVideoElement | undefined;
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
  sampleMetrics(): Promise<StreamSample | undefined>;
  toggleAudio(): void;
  painted(): void;
  resizeViewport(width: number, height: number): void;
  cleanupStream(): void;
  dispose(): void;
  send(message: BrowserStreamClientMessage): boolean;
  handlePointerDown(
    event: PointerEventLike,
    gesture?: () => number | undefined,
  ): { localX: number; localY: number } | null;
  handlePointerUp(event: PointerEventLike, button?: number): void;
  handlePointerMove(event: PointerEventLike): void;
  handleWheel(event: WheelEventLike): void;
  handleCompositionStart(): void;
  handleCompositionEnd(committedText: string): void;
  handleKeyDown(event: KeyEventLike & { preventDefault?: () => void }, gesture?: number): boolean;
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
  type FrameSource = Uint8Array<ArrayBuffer> | Blob;
  let decoding = 0;
  // An update replaces only an older pending stripe at the same row.
  const stripes = new Map<number, Uint8Array<ArrayBuffer>>();
  let metrics = new StreamMetrics();
  const painting = new Set<number>();
  const audio = new SelkiesAudio(
    (on) => send({ type: "desktop-audio", text: on ? "on" : "off" }),
    (on, failed) => callbacks.onAudioChange?.(on, failed),
  );
  let desktopVideo: SelkiesVideo | undefined;
  async function paintDesktop(data: Uint8Array<ArrayBuffer>, generation: number): Promise<void> {
    if (data[0] === 1) {
      audio.receive(data);
      return;
    }
    metrics.receive(data.byteLength);
    if (data[0] === 4) {
      desktopVideo?.receive(data);
      return;
    }
    // Decode the first recovery stripes behind RTC even if rtc-end is still in flight.
    if (data.length < 8 || data[0] !== 3 || desktopVideo?.playing) return;
    if (!desktopVideo?.pending) video?.sample(data.length, true);
    const y = new DataView(data.buffer, data.byteOffset).getUint16(4);
    if (y >= deps.getSession().viewportHeight) return;
    if (stripes.has(y)) metrics.drop();
    stripes.set(y, data.subarray(6));
    // Independent rows decode concurrently. Never reorder updates to the same row.
    while (generation === connectGeneration && painting.size < 3) {
      let row: number | undefined;
      for (const key of stripes.keys()) {
        if (!painting.has(key)) {
          row = key;
          break;
        }
      }
      if (row === undefined) return;
      const stripe = stripes.get(row)!;
      stripes.delete(row);
      painting.add(row);
      try {
        await renderBinaryFrame(stripe, generation, ++nextFrameId, row);
      } finally {
        if (generation === connectGeneration) painting.delete(row);
      }
    }
  }
  let waitingFrame: FrameSource | null = null;
  let nextFrameId = 0;
  let renderedFrameId = 0;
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

  const video = deps.getVideoElement
    ? new VideoReceiver(
        deps.getVideoElement,
        send,
        (info) => {
          metrics.present("H.264 · WebRTC", info.width, info.height);
          if (info.processingDuration !== undefined) metrics.decode(info.processingDuration * 1000);
        },
        (low) => send({ type: "desktop-rate", text: low ? "low" : "normal" }),
      )
    : null;

  async function sampleMetrics() {
    const active = metrics;
    const media = await video?.stats();
    if (active === metrics && connectionState === "connected") return metrics.sample(media);
  }

  function send(payload: BrowserStreamClientMessage | VideoCommand): boolean {
    if (!activeSocket || activeSocket.readyState !== 1) return false;
    try {
      activeSocket.send(JSON.stringify(payload));
      return true;
    } catch {
      return false;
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

  // Allow two independent decodes. A burst may replace the waiting frame, never the last one.
  function enqueueFrame(source: FrameSource): void {
    if (decoding >= 2) {
      if (waitingFrame) metrics.drop();
      waitingFrame = source;
      return;
    }
    decoding++;
    const generation = connectGeneration;
    void renderBinaryFrame(source, generation, ++nextFrameId).finally(() => {
      if (generation !== connectGeneration) {
        return;
      }
      decoding--;
      if (waitingFrame) {
        const next = waitingFrame;
        waitingFrame = null;
        enqueueFrame(next);
      }
    });
  }

  async function renderBinaryFrame(
    source: FrameSource,
    expectedGen: number,
    frameId: number,
    row?: number,
  ): Promise<void> {
    const started = performance.now();
    const stale = () =>
      (row !== undefined && desktopVideo?.playing) ||
      disposed ||
      expectedGen !== connectGeneration ||
      (row === undefined && frameId <= renderedFrameId);
    const blob =
      source instanceof Blob ? source : new Blob([source], { type: detectImageMimeType(source) });
    if (bitmapFn) {
      try {
        const nextBitmap = await bitmapFn(blob);
        if (stale()) {
          nextBitmap.close();
          return;
        }
        metrics.decode(performance.now() - started);
        if (row !== undefined) {
          try {
            callbacks.onStripe?.(nextBitmap, row);
          } finally {
            nextBitmap.close();
          }
        } else {
          currentBitmap?.close();
          renderedFrameId = frameId;
          currentBitmap = nextBitmap;
          callbacks.onFrameReady?.(nextBitmap);
        }
        return;
      } catch {
        // Fall back to ObjectURL + Image below.
      }
    }

    if (urlApi && imageFactory && !stale()) {
      const objectUrl = urlApi.createObjectURL(blob);
      activeObjectUrls.add(objectUrl);
      try {
        const img = imageFactory();
        const loaded = await new Promise<boolean>((resolve) => {
          img.onload = () => resolve(true);
          img.onerror = () => resolve(false);
          img.src = objectUrl;
        });
        if (loaded && !stale()) {
          metrics.decode(performance.now() - started);
          if (row === undefined) renderedFrameId = frameId;
          currentBitmap?.close();
          currentBitmap = null;
          if (row !== undefined) callbacks.onStripe?.(img, row);
          else callbacks.onFrameReady?.(img);
        }
      } finally {
        if (activeObjectUrls.delete(objectUrl)) {
          urlApi.revokeObjectURL(objectUrl);
        }
      }
    }
  }

  let sentViewport: ReturnType<typeof buildViewportStreamMessage> | undefined;
  let resizeTimer: ReturnType<typeof setTimeout> | undefined;

  function syncViewport(width: number, height: number): void {
    if (!activeSocket || activeSocket.readyState !== 1 || width <= 0 || height <= 0) return;
    const viewport = buildViewportStreamMessage(
      width,
      height,
      deps.getSession().engine === "selkies",
    );
    if (sentViewport?.width === viewport.width && sentViewport.height === viewport.height) return;
    send(viewport);
    sentViewport = viewport;
  }

  function resizeViewport(width: number, height: number): void {
    clearTimeout(resizeTimer);
    if (connectionState !== "connected" || width <= 0 || height <= 0) return;
    // A resize restarts the remote screencast. Settle the layout before asking for a new one.
    resizeTimer = setTimeout(() => syncViewport(width, height), 140);
  }

  function cleanupStream(): void {
    audio.close();
    video?.reset();
    metrics = new StreamMetrics();
    clearTimeout(resizeTimer);
    sentViewport = undefined;
    connectGeneration += 1;
    desktopVideo?.close();
    desktopVideo = undefined;
    stripes.clear();
    painting.clear();
    decoding = 0;
    waitingFrame = null;
    callbacks.onLoadingReset?.();
    imeComposing = false;
    handledPrintableInKeydown = false;
    currentCursor = null;
    callbacks.onMindCursorChange?.(null);

    finishMove(false);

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
        metrics = new StreamMetrics();
        setConnectionState("connected");
        if (deps.getSession().engine === "selkies" && callbacks.onDesktopVideo) {
          desktopVideo = new SelkiesVideo(
            (text) => send({ type: "desktop-video", text }),
            (frame) => {
              callbacks.onDesktopVideo?.(frame);
              metrics.present("H.264 · WebCodecs", frame.displayWidth, frame.displayHeight);
              metrics.decode(performance.now() - frame.timestamp / 1000);
            },
            () => video?.begin(true),
          );
          desktopVideo.start();
        }
        const bounds = deps.getStageBounds();
        if (bounds) syncViewport(bounds.width, bounds.height);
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
          if (parsed.type === "rtc-offer") {
            void video?.offer(parsed.sdp);
          } else if (parsed.type === "rtc-end") {
            video?.stop();
          } else if (parsed.type === "desktop-copy" || parsed.type === "desktop-drag") {
            if (deps.getSession().engine === "selkies") callbacks.onDesktopGesture?.(parsed);
          } else if (parsed.type === "desktop-window") {
            if (deps.getSession().engine === "selkies") callbacks.onDesktopWindow?.(parsed.action);
          } else if (parsed.type === "session") {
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
        const data: unknown = event.data;
        const size =
          data instanceof Blob
            ? data.size
            : data instanceof ArrayBuffer || ArrayBuffer.isView(data)
              ? data.byteLength
              : 0;
        if (deps.getSession().engine !== "selkies" && size) {
          metrics.receive(size);
          video?.sample(size);
        }
        if (data instanceof ArrayBuffer && data.byteLength) {
          if (deps.getSession().engine === "selkies") {
            void paintDesktop(new Uint8Array(data), expectedGen);
          } else {
            enqueueFrame(new Uint8Array(data));
          }
        } else if (
          ArrayBuffer.isView(data) &&
          data.byteLength &&
          data.buffer instanceof ArrayBuffer
        ) {
          const bytes = new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
          if (deps.getSession().engine === "selkies") void paintDesktop(bytes, expectedGen);
          else enqueueFrame(bytes);
        } else if (data instanceof Blob && data.size) {
          if (deps.getSession().engine === "selkies") {
            void data
              .arrayBuffer()
              .then((buffer) => {
                if (expectedGen === connectGeneration)
                  void paintDesktop(new Uint8Array(buffer), expectedGen);
              })
              .catch(() => {});
          } else enqueueFrame(data);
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
        video?.stop();
        audio.close();
        desktopVideo?.close();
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

  function finishMove(flush: boolean): void {
    if (pendingMoveFrame !== null) {
      caf?.(pendingMoveFrame);
      pendingMoveFrame = null;
    }
    if (flush && queuedMoveMessage) {
      send(queuedMoveMessage);
    }
    queuedMoveMessage = null;
  }

  function handlePointerDown(
    event: PointerEventLike,
    gesture?: () => number | undefined,
  ): { localX: number; localY: number } | null {
    const mapped = resolvePointer(event);
    if (!mapped?.remote.inside || connectionState !== "connected") {
      return null;
    }
    finishMove(false);
    const session = deps.getSession();
    if (session.mindActive && !session.takeoverActive) {
      callbacks.onAutoTakeover?.();
    }
    const press = buildMouseStreamMessage("mousePressed", mapped.remote, {
      button: mapMouseButton(event.button),
      clickCount: event.detail >= 2 ? 2 : 1,
      modifiers: encodeCdpModifiers(event),
    });
    if (gesture && mapped.remote.y < 80) press.gesture = gesture();
    send(press);
    return { localX: mapped.localX, localY: mapped.localY };
  }

  function handlePointerUp(event: PointerEventLike, button = event.button): void {
    finishMove(true);
    const mapped = resolvePointer(event);
    if (!mapped) {
      return;
    }
    send(
      buildMouseStreamMessage("mouseReleased", mapped.remote, {
        button: mapMouseButton(button),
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
    if (!mapped || (!mapped.remote.inside && !event.buttons)) {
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
    if (!mapped?.remote.inside) {
      return;
    }
    finishMove(true);
    event.preventDefault?.();
    const mode = event.deltaMode;
    const session = deps.getSession();
    const line = mode === 1 ? 16 : 1;
    send(
      buildMouseStreamMessage("mouseWheel", mapped.remote, {
        button: "none",
        clickCount: 0,
        deltaX: event.deltaX * (mode === 2 ? session.viewportWidth : line),
        deltaY: event.deltaY * (mode === 2 ? session.viewportHeight : line),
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

  function handleKeyDown(
    event: KeyEventLike & { preventDefault?: () => void },
    gesture?: number,
  ): boolean {
    handledPrintableInKeydown = false;
    const msg = buildKeyStreamMessage("keyDown", event, imeComposing);
    if (!msg) {
      return false;
    }
    if (
      event.key === "Enter" ||
      event.key === "Tab" ||
      event.key === "Backspace" ||
      event.key.startsWith("Arrow") ||
      event.key === " " ||
      event.key === "PageUp" ||
      event.key === "PageDown"
    ) {
      event.preventDefault?.();
    }
    if (gesture) msg.gesture = gesture;
    handledPrintableInKeydown = Boolean(msg.text && event.key !== "Enter" && event.key !== " ");
    send(msg);
    return true;
  }

  function handleKeyUp(event: KeyEventLike): void {
    handledPrintableInKeydown = false;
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
    sampleMetrics,
    painted: () => {
      if (!video?.active && !desktopVideo?.playing)
        metrics.present("JPEG", currentBitmap?.width, currentBitmap?.height);
    },
    resizeViewport,
    toggleAudio() {
      if (deps.getSession().engine === "selkies" && activeSocket?.readyState === 1)
        void audio.toggle();
    },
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
