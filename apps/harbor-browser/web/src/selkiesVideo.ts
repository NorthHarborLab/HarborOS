// The session starts in JPEG mode. Request Annex B only when the browser can
// decode it locally. A failed first frame must leave a usable desktop.
export class SelkiesVideo {
  private decoder?: VideoDecoder;
  private deadline?: ReturnType<typeof setTimeout>;
  private closed = false;
  private ready = false;
  private keySeen = false;

  constructor(
    private readonly request: (codec: "jpeg" | "h264") => void,
    private readonly draw: (frame: VideoFrame) => void,
    private readonly alternate?: () => void,
  ) {}

  start(): void {
    if (!globalThis.isSecureContext || typeof VideoDecoder === "undefined")
      return this.alternate?.();
    try {
      this.decoder = new VideoDecoder({
        output: (frame) => {
          try {
            if (!this.decoder) return;
            clearTimeout(this.deadline);
            this.ready = true;
            this.draw(frame);
          } finally {
            frame.close();
          }
        },
        error: () => this.fallback(),
      });
      this.decoder.configure({ codec: "avc1.640033", optimizeForLatency: true });
      this.deadline = setTimeout(() => this.fallback(), 5000);
      this.request("h264");
    } catch {
      this.fallback();
    }
  }

  // Selkies 2.3.2 sends complete video access units after its 12-byte header.
  receive(data: Uint8Array<ArrayBuffer>): void {
    if (!this.decoder || data.length <= 12 || data[0] !== 4 || data[1]! >> 4 !== 1) return;
    const key = (data[1]! & 7) === 1;
    if (!key && !this.keySeen) return;
    this.keySeen = true;
    try {
      if (this.decoder.decodeQueueSize > 12) return this.fallback();
      this.decoder.decode(
        new EncodedVideoChunk({
          type: key ? "key" : "delta",
          timestamp: Math.round(performance.now() * 1000),
          data: data.subarray(12),
        }),
      );
    } catch {
      this.fallback();
    }
  }

  get pending(): boolean {
    return !!this.decoder;
  }

  get playing(): boolean {
    return this.ready;
  }

  private fallback(): void {
    if (this.closed) return;
    this.close();
    this.request("jpeg");
    this.alternate?.();
  }

  close(): void {
    this.closed = true;
    clearTimeout(this.deadline);
    if (this.decoder && this.decoder.state !== "closed") this.decoder.close();
    this.decoder = undefined;
    this.ready = false;
    this.keySeen = false;
  }
}
