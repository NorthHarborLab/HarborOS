export type StreamPath = "JPEG" | "H.264 · WebRTC" | "H.264 · WebCodecs";

export interface StreamSample {
  path: StreamPath;
  fps: number;
  mbps: number;
  decodeMs?: number;
  rttMs?: number;
  dropped: number;
  width?: number;
  height?: number;
}

// Only count actual presentation callbacks. Several JPEG stripes may share one paint.
export class StreamMetrics {
  private start = performance.now();
  private bytes = 0;
  private frames = 0;
  private decodeTime = 0;
  private decoded = 0;
  private dropped = 0;
  private path: StreamPath = "JPEG";
  private width?: number;
  private height?: number;

  receive(bytes: number) {
    this.bytes += bytes;
  }
  drop() {
    this.dropped++;
  }
  decode(ms: number) {
    if (!Number.isFinite(ms) || ms < 0) return;
    this.decoded++;
    this.decodeTime += ms;
  }
  present(path: StreamPath, width?: number, height?: number) {
    if (path !== this.path) {
      this.start = performance.now();
      this.bytes = this.frames = this.decoded = this.decodeTime = this.dropped = 0;
    }
    this.frames++;
    this.path = path;
    this.width = width;
    this.height = height;
  }

  sample(rtc?: { bytes: number; rttMs?: number; dropped: number }): StreamSample {
    const now = performance.now();
    const elapsed = Math.max(1, now - this.start);
    const result = {
      path: this.path,
      fps: Math.round((1000 * this.frames) / elapsed),
      mbps: ((this.bytes + (rtc?.bytes ?? 0)) * 8) / (elapsed * 1000),
      decodeMs: this.decoded ? this.decodeTime / this.decoded : undefined,
      rttMs: rtc?.rttMs,
      dropped: Math.round(((this.dropped + (rtc?.dropped ?? 0)) * 1000) / elapsed),
      width: this.width,
      height: this.height,
    };
    this.start = now;
    this.bytes = this.frames = this.decoded = this.decodeTime = this.dropped = 0;
    return result;
  }
}
