import type { VoiceVisualState } from "./types";

interface BrowserSpeechRecognitionResultItem {
  transcript: string;
}

interface BrowserSpeechRecognitionResult {
  readonly isFinal: boolean;
  readonly length: number;
  [index: number]: BrowserSpeechRecognitionResultItem | undefined;
}

interface BrowserSpeechRecognitionEvent {
  readonly resultIndex: number;
  readonly results: {
    readonly length: number;
    [index: number]: BrowserSpeechRecognitionResult | undefined;
  };
}

interface BrowserSpeechRecognition {
  lang: string;
  continuous: boolean;
  interimResults: boolean;
  onresult: ((ev: BrowserSpeechRecognitionEvent) => void) | null;
  onerror: (() => void) | null;
  onend: (() => void) | null;
  start(): void;
  stop(): void;
  abort(): void;
}

type SpeechRecognitionCtor = new () => BrowserSpeechRecognition;

function getSpeechRecognitionCtor(): SpeechRecognitionCtor | null {
  if (typeof window === "undefined") return null;
  const win = window as unknown as Record<string, unknown>;
  const ctor = win.SpeechRecognition ?? win.webkitSpeechRecognition;
  return typeof ctor === "function" ? (ctor as SpeechRecognitionCtor) : null;
}

export function isSecureVoiceContext(): boolean {
  if (typeof window === "undefined") return false;
  return Boolean(
    window.isSecureContext &&
    typeof navigator !== "undefined" &&
    navigator.mediaDevices &&
    typeof navigator.mediaDevices.getUserMedia === "function",
  );
}

export function canUseLiveVoiceRecognition(): boolean {
  return getSpeechRecognitionCtor() !== null || isSecureVoiceContext();
}

export async function blobToBase64(blob: Blob): Promise<string> {
  const buf = await blob.arrayBuffer();
  const bytes = new Uint8Array(buf);
  let binary = "";
  const chunkSize = 0x8000;
  for (let i = 0; i < bytes.length; i += chunkSize) {
    const slice = bytes.subarray(i, Math.min(i + chunkSize, bytes.length));
    binary += String.fromCharCode(...slice);
  }
  return btoa(binary);
}

export interface AcousticController {
  playBreathPrelude(durationMs?: number): Promise<void>;
  playReplyVoice(options: {
    spokenBrief: string;
    audioBase64?: string | null;
    mimeType?: string | null;
    locale: string;
    withPrelude: boolean;
    onStateChange?: (state: VoiceVisualState) => void;
    onLevel?: (level: number) => void;
  }): Promise<void>;
  interruptPlayback(): void;
  startVoiceCapture(options: {
    locale: string;
    onInterimText?: (text: string) => void;
    onFinalText?: (text: string) => void;
    onAudioBlob?: (blob: Blob, mimeType: string) => void;
    onLevel?: (rms: number) => void;
    onError?: () => void;
    onEnd?: () => void;
  }): Promise<boolean>;
  stopVoiceCapture(discard?: boolean): void;
  dispose(): void;
}

export function createAcousticController(): AcousticController {
  let audioCtx: AudioContext | null = null;
  let finishPlayback: (() => void) | undefined;
  let activeAudioEl: HTMLAudioElement | null = null;
  let activeAudioUrl: string | null = null;
  let activeRecognition: BrowserSpeechRecognition | null = null;
  let activeMediaStream: MediaStream | null = null;
  let activeRecorder: MediaRecorder | null = null;
  let levelRafId: number | null = null;
  let playbackGeneration = 0;
  let captureGeneration = 0;

  function ensureAudioContext(): AudioContext | null {
    if (typeof window === "undefined") return null;
    const Ctor =
      window.AudioContext ??
      ((window as unknown as Record<string, unknown>).webkitAudioContext as typeof AudioContext | undefined);
    if (!Ctor) return null;
    if (!audioCtx || audioCtx.state === "closed") {
      audioCtx = new Ctor();
    }
    if (audioCtx.state === "suspended") {
      void audioCtx.resume().catch(() => {});
    }
    return audioCtx;
  }

  let releaseMeter: (() => void) | undefined;

  // Keep native playback intact when Web Audio is suspended or not available.
  function meterPlayback(el: HTMLAudioElement, report: (level: number) => void) {
    const ctx = ensureAudioContext();
    if (!ctx || ctx.state !== "running") return;
    const analyser = ctx.createAnalyser();
    analyser.fftSize = 256;
    const source = ctx.createMediaElementSource(el);
    source.connect(ctx.destination);
    source.connect(analyser);
    const samples = new Uint8Array(analyser.fftSize);
    let frame: number;
    const tick = () => {
      analyser.getByteTimeDomainData(samples);
      let energy = 0;
      for (const sample of samples) energy += ((sample - 128) / 128) ** 2;
      report(Math.min(1, Math.sqrt(energy / samples.length) * 4));
      frame = requestAnimationFrame(tick);
    };
    frame = requestAnimationFrame(tick);
    releaseMeter = () => {
      cancelAnimationFrame(frame);
      source.disconnect();
      analyser.disconnect();
      report(0);
    };
  }

  function cleanupAudioElement(): void {
    releaseMeter?.();
    releaseMeter = undefined;
    if (activeAudioEl) {
      activeAudioEl.pause();
      activeAudioEl.src = "";
      activeAudioEl = null;
    }
    if (activeAudioUrl) {
      URL.revokeObjectURL(activeAudioUrl);
      activeAudioUrl = null;
    }
  }

  function interruptPlayback(): void {
    playbackGeneration += 1;
    finishPlayback?.();
    finishPlayback = undefined;
    cleanupAudioElement();
    if (typeof window !== "undefined" && "speechSynthesis" in window) {
      try {
        window.speechSynthesis.cancel();
      } catch {
        // Ignore restricted synthesis cancel errors.
      }
    }
  }

  async function playBreathPrelude(durationMs = 480): Promise<void> {
    const ctx = ensureAudioContext();
    if (!ctx) return;
    const gen = playbackGeneration;
    const durSec = Math.max(0.18, Math.min(0.8, durationMs / 1000));
    const now = ctx.currentTime;

    const osc1 = ctx.createOscillator();
    const osc2 = ctx.createOscillator();
    const gain = ctx.createGain();

    osc1.type = "sine";
    osc2.type = "triangle";
    osc1.frequency.setValueAtTime(220, now);
    osc1.frequency.exponentialRampToValueAtTime(330, now + durSec);
    osc2.frequency.setValueAtTime(440, now);
    osc2.frequency.exponentialRampToValueAtTime(495, now + durSec);

    gain.gain.setValueAtTime(0.0001, now);
    gain.gain.exponentialRampToValueAtTime(0.045, now + durSec * 0.45);
    gain.gain.exponentialRampToValueAtTime(0.0001, now + durSec);

    osc1.connect(gain);
    osc2.connect(gain);
    gain.connect(ctx.destination);

    osc1.start(now);
    osc2.start(now);
    osc1.stop(now + durSec + 0.02);
    osc2.stop(now + durSec + 0.02);

    await new Promise<void>((resolve) => {
      window.setTimeout(() => {
        if (gen !== playbackGeneration) {
          try {
            gain.disconnect();
          } catch {
            // Ignore disconnect errors.
          }
        }
        resolve();
      }, durationMs);
    });
  }

  async function playReplyVoice(options: {
    spokenBrief: string;
    audioBase64?: string | null;
    mimeType?: string | null;
    locale: string;
    withPrelude: boolean;
    onStateChange?: (state: VoiceVisualState) => void;
    onLevel?: (level: number) => void;
  }): Promise<void> {
    interruptPlayback();
    const myGen = playbackGeneration;
    if (options.withPrelude) {
      options.onStateChange?.("prelude");
      await playBreathPrelude(460);
      if (myGen !== playbackGeneration) return;
    }

    if (options.audioBase64) {
      try {
        const bin = atob(options.audioBase64);
        const bytes = new Uint8Array(bin.length);
        for (let i = 0; i < bin.length; i += 1) {
          bytes[i] = bin.charCodeAt(i);
        }
        const blob = new Blob([bytes], { type: options.mimeType || "audio/mpeg" });
        activeAudioUrl = URL.createObjectURL(blob);
        const el = new Audio(activeAudioUrl);
        activeAudioEl = el;
        if (options.onLevel) {
          try {
            meterPlayback(el, options.onLevel);
          } catch {
            /* State-only animation fallback. */
          }
        }
        el.onplaying = () => {
          if (myGen === playbackGeneration) options.onStateChange?.("speaking");
        };
        await new Promise<void>((resolve) => {
          finishPlayback = resolve;
          el.onended = () => resolve();
          el.onerror = () => resolve();
          void el.play().catch(() => resolve());
        });
        if (myGen === playbackGeneration) {
          finishPlayback = undefined;
          cleanupAudioElement();
          options.onStateChange?.("idle");
        }
        return;
      } catch {
        cleanupAudioElement();
      }
    }

    if (
      options.spokenBrief.trim() &&
      typeof window !== "undefined" &&
      "speechSynthesis" in window &&
      typeof SpeechSynthesisUtterance !== "undefined"
    ) {
      await new Promise<void>((resolve) => {
        finishPlayback = resolve;
        const utter = new SpeechSynthesisUtterance(options.spokenBrief);
        utter.lang = options.locale === "en-US" ? "en-US" : "zh-CN";
        utter.rate = 1.04;
        utter.onstart = () => {
          if (myGen === playbackGeneration) options.onStateChange?.("speaking");
        };
        utter.onend = () => resolve();
        utter.onerror = () => resolve();
        try {
          window.speechSynthesis.speak(utter);
        } catch {
          resolve();
        }
      });
    }

    if (myGen === playbackGeneration) {
      finishPlayback = undefined;
      options.onStateChange?.("idle");
    }
  }

  function stopMicStream(): void {
    if (levelRafId !== null && typeof window !== "undefined") {
      window.cancelAnimationFrame(levelRafId);
      levelRafId = null;
    }
    if (activeMediaStream) {
      for (const track of activeMediaStream.getTracks()) {
        track.stop();
      }
      activeMediaStream = null;
    }
  }

  function stopVoiceCapture(discard = false): void {
    captureGeneration += 1;
    if (discard && activeRecorder) activeRecorder.onstop = null;
    if (activeRecognition) {
      try {
        activeRecognition.onresult = null;
        activeRecognition.onend = null;
        activeRecognition.onerror = null;
        activeRecognition.stop();
      } catch {
        // Ignore stop race.
      }
      activeRecognition = null;
    }
    if (activeRecorder && activeRecorder.state !== "inactive") {
      try {
        activeRecorder.stop();
      } catch {
        // Ignore recorder stop race.
      }
    }
    if (discard) activeRecorder = null;
    stopMicStream();
  }

  async function startVoiceCapture(options: {
    locale: string;
    onInterimText?: (text: string) => void;
    onFinalText?: (text: string) => void;
    onAudioBlob?: (blob: Blob, mimeType: string) => void;
    onLevel?: (rms: number) => void;
    onError?: () => void;
    onEnd?: () => void;
  }): Promise<boolean> {
    // 开口即打断 (Barge-in): 一旦用户启动语音输入, 立即切断主脑当前播报
    interruptPlayback();
    stopVoiceCapture(true);
    const capture = captureGeneration;

    // 优先开启麦克风电平监测用于驱动语音波形; 若存在 MediaRecorder 且无原生识别器则录制音频走后端转写
    const RecognitionCtor = getSpeechRecognitionCtor();
    if (isSecureVoiceContext()) {
      try {
        const stream = await navigator.mediaDevices.getUserMedia({
          audio: { echoCancellation: true, noiseSuppression: true },
        });
        if (capture !== captureGeneration) {
          for (const track of stream.getTracks()) track.stop();
          return false;
        }
        activeMediaStream = stream;
        const ctx = ensureAudioContext();
        if (ctx && options.onLevel) {
          const source = ctx.createMediaStreamSource(stream);
          const analyser = ctx.createAnalyser();
          analyser.fftSize = 256;
          source.connect(analyser);
          const data = new Uint8Array(analyser.frequencyBinCount);
          const sampleLevel = () => {
            if (!activeMediaStream) return;
            analyser.getByteTimeDomainData(data);
            let sumSq = 0;
            for (let i = 0; i < data.length; i += 1) {
              const norm = ((data[i] ?? 128) - 128) / 128;
              sumSq += norm * norm;
            }
            const rms = Math.min(1, Math.sqrt(sumSq / data.length) * 3.4);
            options.onLevel?.(rms);
            levelRafId = window.requestAnimationFrame(sampleLevel);
          };
          levelRafId = window.requestAnimationFrame(sampleLevel);
        }

        if (!RecognitionCtor && typeof MediaRecorder !== "undefined") {
          const chunks: BlobPart[] = [];
          const mime = MediaRecorder.isTypeSupported("audio/webm") ? "audio/webm" : "audio/ogg";
          const recorder = new MediaRecorder(stream);
          activeRecorder = recorder;
          recorder.ondataavailable = (ev) => {
            if (ev.data.size > 0) chunks.push(ev.data);
          };
          recorder.onstop = () => {
            if (activeRecorder !== recorder) return;
            activeRecorder = null;
            stopMicStream();
            if (chunks.length > 0) {
              options.onAudioBlob?.(new Blob(chunks, { type: mime }), mime);
            }
          };
          recorder.start();
          return true;
        }
      } catch {
        if (capture !== captureGeneration) return false;
        stopMicStream();
      }
    }

    if (RecognitionCtor) {
      try {
        const rec = new RecognitionCtor();
        activeRecognition = rec;
        rec.lang = options.locale === "en-US" ? "en-US" : "zh-CN";
        rec.continuous = false;
        rec.interimResults = true;
        let latestText = "";
        rec.onresult = (event) => {
          let combined = "";
          let hasFinal = false;
          for (let i = event.resultIndex; i < event.results.length; i += 1) {
            const res = event.results[i];
            const piece = res?.[0]?.transcript ?? "";
            combined += piece;
            if (res?.isFinal) hasFinal = true;
          }
          latestText = combined.trim();
          if (hasFinal && latestText) {
            options.onFinalText?.(latestText);
          } else if (latestText) {
            options.onInterimText?.(latestText);
          }
        };
        rec.onerror = () => {
          stopMicStream();
          options.onError?.();
        };
        rec.onend = () => {
          activeRecognition = null;
          stopMicStream();
          options.onEnd?.();
        };
        rec.start();
        return true;
      } catch {
        activeRecognition = null;
        stopMicStream();
      }
    }

    stopMicStream();
    options.onError?.();
    return false;
  }

  function dispose(): void {
    interruptPlayback();
    stopVoiceCapture(true);
    if (audioCtx && audioCtx.state !== "closed") {
      void audioCtx.close().catch(() => {});
      audioCtx = null;
    }
  }

  return {
    playBreathPrelude,
    playReplyVoice,
    interruptPlayback,
    startVoiceCapture,
    stopVoiceCapture,
    dispose,
  };
}
