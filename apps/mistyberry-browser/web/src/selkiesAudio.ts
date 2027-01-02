import type { OpusDecoder } from "opus-decoder";

// A viewer subscribes only after a local click. Web Audio also works on LAN HTTP.
export class SelkiesAudio {
  private context?: AudioContext;
  private decoder?: OpusDecoder;
  private deadline?: ReturnType<typeof setTimeout>;
  private next = 0;

  constructor(
    private readonly subscribe: (on: boolean) => void,
    private readonly changed: (on: boolean, failed: boolean) => void,
  ) {}

  async toggle() {
    if (this.context) {
      this.close();
      return;
    }
    let context: AudioContext | undefined;
    try {
      context = this.context = new AudioContext({ latencyHint: "interactive" });
      this.changed(true, false);
      this.deadline = setTimeout(() => this.close(true), 8000);
      const [, { OpusDecoder }] = await Promise.all([context.resume(), import("opus-decoder")]);
      if (this.context !== context) return;
      const decoder = new OpusDecoder({ channels: 2 });
      await decoder.ready;
      if (this.context !== context) {
        decoder.free();
        return;
      }
      this.decoder = decoder;
      this.subscribe(true);
    } catch {
      if (this.context === context) this.close(true);
    }
  }

  receive(packet: Uint8Array) {
    const context = this.context;
    if (
      !context ||
      !this.decoder ||
      packet[0] !== 1 ||
      packet.length < 2 ||
      packet.length > 1277 ||
      (packet[1]! & 127) !== 0
    )
      return;
    // The server translates AUDIO_STARTED to an empty packet, including on silent tabs.
    clearTimeout(this.deadline);
    if (packet.length === 2 || context.state !== "running") return;
    try {
      const pcm = this.decoder.decodeFrame(packet.subarray(2));
      if (pcm.errors.length || !pcm.samplesDecoded || pcm.samplesDecoded > 5760) return;
      const now = context.currentTime;
      if (this.next > now + 0.16) return;
      if (this.next < now) this.next = now + 0.06;
      const buffer = context.createBuffer(2, pcm.samplesDecoded, pcm.sampleRate);
      for (let i = 0; i < 2; i++) buffer.getChannelData(i).set(pcm.channelData[i]!);
      const source = context.createBufferSource();
      source.buffer = buffer;
      source.connect(context.destination);
      source.start(this.next);
      this.next += buffer.duration;
    } catch {
      this.close(true);
    }
  }

  close(failed = false) {
    clearTimeout(this.deadline);
    if (this.decoder) this.subscribe(false);
    this.decoder?.free();
    this.decoder = undefined;
    void this.context?.close().catch(() => {});
    this.context = undefined;
    this.next = 0;
    this.changed(false, failed);
  }
}
