export type VideoCommand = {
  type: "rtc-start" | "rtc-answer" | "rtc-ready" | "rtc-stop";
  text?: string;
};

// Keep the original socket for input and recovery. Only sustained motion warrants
// an encoder, and no pixels are switched until Chrome actually presents a frame.
export class VideoReceiver {
  private peer?: RTCPeerConnection;
  private pending = false;
  private playing = false;
  private deadline?: ReturnType<typeof setTimeout>;
  private nextAttempt = 0;
  private start = 0;
  private frames = 0;
  private bytes = 0;
  private callback?: number;
  private desktop = false;
  private lastBytes = 0;
  private lastDropped = 0;
  private lastLost = 0;
  private lastPackets = 0;
  private reduced = false;
  private good = 0;

  constructor(
    private readonly element: () => HTMLVideoElement | undefined,
    private readonly send: (command: VideoCommand) => void,
    private readonly presented?: (info: VideoFrameCallbackMetadata) => void,
    private readonly tune?: (reduced: boolean) => void,
  ) {}

  sample(size: number, desktop = false): void {
    if (this.pending || this.peer || typeof RTCPeerConnection === "undefined") return;
    const now = performance.now();
    if (now < this.nextAttempt || document.hidden) return;
    if (!this.start || now - this.start > 2400) {
      this.start = now;
      this.bytes = this.frames = 0;
    }
    this.bytes += size;
    this.frames++;
    const elapsed = now - this.start;
    if (elapsed < (desktop ? 600 : 1400)) return;
    this.start = 0;
    // Ignore occasional cursor changes and pages cheaper than the video stream.
    if (
      this.frames * 1000 < elapsed * (desktop ? 8 : 18) ||
      this.bytes * 8 < elapsed * (desktop ? 1200 : 3000)
    )
      return;
    this.begin(desktop);
  }

  begin(desktop: boolean): void {
    if (
      this.pending ||
      this.peer ||
      typeof RTCPeerConnection === "undefined" ||
      document.hidden ||
      performance.now() < this.nextAttempt
    )
      return;
    this.desktop = desktop;
    const video = this.element();
    if (!video?.requestVideoFrameCallback) return;
    this.pending = true;
    this.deadline = setTimeout(() => this.stop(true), 7500);
    const host = location.hostname.replace(/^\[|\]$/g, "");
    this.send({ type: "rtc-start", text: host === "localhost" ? "127.0.0.1" : host });
  }

  async offer(sdp: string): Promise<void> {
    if (!this.pending || this.peer) return;
    const video = this.element();
    if (!video) return this.stop(true);
    let connection: RTCPeerConnection | undefined;
    try {
      const pc = new RTCPeerConnection({ iceServers: [] });
      connection = this.peer = pc;
      pc.onconnectionstatechange = () => {
        if (this.peer === pc && ["failed", "disconnected", "closed"].includes(pc.connectionState)) {
          this.stop(true);
        }
      };
      pc.ontrack = ({ track, receiver }) => {
        if (this.peer !== pc || track.kind !== "video") return;
        // Leave room for two or three frames of jitter without queuing a long video buffer.
        if ("jitterBufferTarget" in receiver) {
          try {
            receiver.jitterBufferTarget = 45;
          } catch {
            // Some browsers expose the property but only support automatic buffering.
          }
        }
        video.srcObject = new MediaStream([track]);
        const present: VideoFrameRequestCallback = (_, info) => {
          if (this.peer !== pc) return;
          if (!this.playing) {
            this.playing = true;
            video.classList.add("is-playing");
            this.send({ type: "rtc-ready" });
          }
          this.presented?.(info);
          clearTimeout(this.deadline);
          this.deadline = setTimeout(() => this.stop(true), this.desktop ? 6000 : 2400);
          this.callback = video.requestVideoFrameCallback(present);
        };
        this.callback = video.requestVideoFrameCallback(present);
        void video.play().catch(() => {
          if (this.peer === pc) this.stop(true);
        });
      };
      await pc.setRemoteDescription({ type: "offer", sdp });
      if (this.peer !== pc) return;
      const answer = await pc.createAnswer();
      if (this.peer !== pc) return;
      await pc.setLocalDescription(answer);
      if (this.peer !== pc) return;
      const lines = answer.sdp?.split(/\r?\n/) ?? [];
      if (!lines.includes("a=recvonly") || !lines.includes("a=setup:active"))
        return this.stop(true);
      const values = ["a=ice-ufrag:", "a=ice-pwd:", "a=fingerprint:sha-256 "].map((key) =>
        lines.find((line) => line.startsWith(key))?.slice(key.length),
      );
      if (values.some((v) => !v)) return this.stop(true);
      this.send({ type: "rtc-answer", text: values.join(" ") });
    } catch {
      if (this.peer === connection) this.stop(true);
    }
  }

  // Local WebRTC counters only. No extra HTTP requests or stats endpoint.
  async stats() {
    const pc = this.peer;
    if (!pc || !this.playing) return;
    try {
      const report = await pc.getStats();
      if (pc !== this.peer) return;
      let bytes = 0,
        dropped = 0,
        received = 0,
        lost = 0;
      let rttMs: number | undefined;
      report.forEach((item) => {
        if (item.type === "inbound-rtp" && item.kind === "video") {
          bytes += item.bytesReceived ?? 0;
          dropped += item.framesDropped ?? 0;
          received += item.packetsReceived ?? 0;
          lost += item.packetsLost ?? 0;
        }
        if (
          item.type === "candidate-pair" &&
          item.state === "succeeded" &&
          item.nominated &&
          typeof item.currentRoundTripTime === "number"
        ) {
          rttMs = item.currentRoundTripTime * 1000;
        }
      });
      const result = {
        bytes: Math.max(0, bytes - this.lastBytes),
        dropped: Math.max(0, dropped - this.lastDropped),
        rttMs,
      };
      const packets = received - this.lastPackets;
      const missing = lost - this.lastLost;
      this.lastBytes = bytes;
      this.lastDropped = dropped;
      this.lastPackets = received;
      this.lastLost = lost;
      if (this.desktop && packets > 30) {
        const slow = missing > packets * 0.03 || result.dropped >= 4 || (rttMs ?? 0) > 200;
        this.good = slow ? 0 : this.good + 1;
        if (slow !== this.reduced && (slow || this.good >= 6)) {
          this.reduced = slow;
          this.tune?.(slow);
        }
      }
      return result;
    } catch {
      return;
    }
  }

  get active() {
    return this.playing;
  }

  reset() {
    this.stop();
    this.nextAttempt = 0;
  }

  stop(notify = false): void {
    const active = this.pending || this.peer;
    const pc = this.peer;
    this.peer = undefined;
    this.pending = false;
    this.start = 0;
    clearTimeout(this.deadline);
    const video = this.element();
    if (video && active) {
      if (this.callback !== undefined) video.cancelVideoFrameCallback(this.callback);
      video.classList.remove("is-playing");
      video.srcObject = null;
    }
    this.callback = undefined;
    pc?.close();
    if (active) {
      this.nextAttempt = performance.now() + (this.playing ? 3500 : 30000);
      if (notify) this.send({ type: "rtc-stop" });
    }
    this.lastBytes = this.lastDropped = this.lastPackets = this.lastLost = this.good = 0;
    this.reduced = false;
    this.playing = false;
  }
}
