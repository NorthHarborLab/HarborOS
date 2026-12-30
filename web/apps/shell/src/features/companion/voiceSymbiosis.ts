import type { CompanionVoiceVisualState } from "./types";

interface SpeechRecognitionAlternativeLike {
  transcript: string;
}

interface SpeechRecognitionResultLike {
  readonly isFinal: boolean;
  readonly length: number;
  [index: number]: SpeechRecognitionAlternativeLike | undefined;
}

interface SpeechRecognitionEventLike {
  readonly resultIndex: number;
  readonly results: {
    readonly length: number;
    [index: number]: SpeechRecognitionResultLike | undefined;
  };
}

interface SpeechRecognitionLike {
  lang: string;
  continuous: boolean;
  interimResults: boolean;
  onresult: ((event: SpeechRecognitionEventLike) => void) | null;
  onerror: ((event: { error?: string }) => void) | null;
  onend: (() => void) | null;
  start(): void;
  stop(): void;
  abort(): void;
}

type SpeechRecognitionCtor = new () => SpeechRecognitionLike;

function resolveSpeechRecognitionCtor(): SpeechRecognitionCtor | null {
  if (typeof window === "undefined") return null;
  const win = window as unknown as Record<string, unknown>;
  const ctor = win.SpeechRecognition ?? win.webkitSpeechRecognition;
  return typeof ctor === "function" ? (ctor as SpeechRecognitionCtor) : null;
}

export async function blobToBase64Payload(blob: Blob): Promise<string> {
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let binary = "";
  const chunk = 8192;
  for (let i = 0; i < bytes.length; i += chunk) {
    const slice = bytes.subarray(i, Math.min(i + chunk, bytes.length));
    for (let j = 0; j < slice.length; j += 1) {
      binary += String.fromCharCode(slice[j]!);
    }
  }
  return btoa(binary);
}

export interface ShellVoiceSymbiosisController {
  playPrelude(durationMs?: number): Promise<void>;
  playSpokenReply(options: {
    spokenBrief: string;
    audioBase64?: string | null;
    mimeType?: string | null;
    locale?: string;
    withPrelude?: boolean;
    onStateChange?: (state: CompanionVoiceVisualState) => void;
  }): Promise<void>;
  interruptPlayback(): void;
  startVoiceCapture(options: {
    locale?: string;
    onInterimText: (text: string) => void;
    onFinalText: (text: string) => void;
    onAudioBlob: (blob: Blob, mimeType: string) => void;
    onLevel: (level: number) => void;
    onError: (code: string) => void;
  }): Promise<boolean>;
  stopVoiceCapture(discard?: boolean): void;
  dispose(): void;
}

export function createShellVoiceSymbiosis(): ShellVoiceSymbiosisController {
  let audioCtx: AudioContext | null = null;
  let activeAudio: HTMLAudioElement | null = null;
  let activeAudioUrl: string | null = null;
  let recognition: SpeechRecognitionLike | null = null;
  let mediaRecorder: MediaRecorder | null = null;
  let mediaStream: MediaStream | null = null;
  let rafId = 0;
  let playbackToken = 0;
  let captureToken = 0;

  function ensureAudioContext(): AudioContext | null {
    if (typeof window === "undefined") return null;
    if (audioCtx) return audioCtx;
    const win = window as unknown as {
      AudioContext?: typeof AudioContext;
      webkitAudioContext?: typeof AudioContext;
    };
    const Ctor = win.AudioContext ?? win.webkitAudioContext;
    if (!Ctor) return null;
    try {
      audioCtx = new Ctor();
      return audioCtx;
    } catch {
      return null;
    }
  }

  function cleanupAudioElement(): void {
    if (activeAudio) {
      try {
        activeAudio.pause();
        activeAudio.src = "";
      } catch {
        // Ignore teardown failures.
      }
      activeAudio = null;
    }
    if (activeAudioUrl) {
      try {
        URL.revokeObjectURL(activeAudioUrl);
      } catch {
        // Ignore URL cleanup errors.
      }
      activeAudioUrl = null;
    }
  }

  function interruptPlayback(): void {
    playbackToken += 1;
    cleanupAudioElement();
    if (typeof window !== "undefined" && "speechSynthesis" in window) {
      try {
        window.speechSynthesis.cancel();
      } catch {
        // Ignore TTS cancel errors.
      }
    }
  }

  async function playPrelude(durationMs = 460): Promise<void> {
    const ctx = ensureAudioContext();
    if (!ctx) {
      await new Promise<void>((resolve) => setTimeout(resolve, Math.min(durationMs, 180)));
      return;
    }
    try {
      if (ctx.state === "suspended") {
        await ctx.resume();
      }
      const now = ctx.currentTime;
      const sec = Math.max(0.24, durationMs / 1000);
      const oscA = ctx.createOscillator();
      const oscB = ctx.createOscillator();
      const gain = ctx.createGain();
      oscA.type = "sine";
      oscB.type = "triangle";
      oscA.frequency.setValueAtTime(396, now);
      oscA.frequency.exponentialRampToValueAtTime(528, now + sec);
      oscB.frequency.setValueAtTime(594, now);
      oscB.frequency.exponentialRampToValueAtTime(792, now + sec);
      gain.gain.setValueAtTime(0.0001, now);
      gain.gain.exponentialRampToValueAtTime(0.04, now + sec * 0.35);
      gain.gain.exponentialRampToValueAtTime(0.0001, now + sec);
      oscA.connect(gain);
      oscB.connect(gain);
      gain.connect(ctx.destination);
      oscA.start(now);
      oscB.start(now);
      oscA.stop(now + sec + 0.02);
      oscB.stop(now + sec + 0.02);
    } catch {
      // Ignore autoplay block on un-interacted documents.
    }
    await new Promise<void>((resolve) => setTimeout(resolve, durationMs));
  }

  async function playSpokenReply(options: {
    spokenBrief: string;
    audioBase64?: string | null;
    mimeType?: string | null;
    locale?: string;
    withPrelude?: boolean;
    onStateChange?: (state: CompanionVoiceVisualState) => void;
  }): Promise<void> {
    interruptPlayback();
    const myToken = playbackToken;
    if (options.withPrelude) {
      options.onStateChange?.("prelude");
      await playPrelude(460);
      if (myToken !== playbackToken) return;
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
        const audio = new Audio(activeAudioUrl);
        activeAudio = audio;
        options.onStateChange?.("speaking");
        await new Promise<void>((resolve) => {
          audio.onended = () => resolve();
          audio.onerror = () => resolve();
          audio.play().catch(() => resolve());
        });
        if (myToken === playbackToken) {
          cleanupAudioElement();
          options.onStateChange?.("idle");
        }
        return;
      } catch {
        cleanupAudioElement();
      }
    }

    const brief = options.spokenBrief.trim();
    if (!brief || typeof window === "undefined" || !("speechSynthesis" in window)) {
      options.onStateChange?.("idle");
      return;
    }
    try {
      const utter = new SpeechSynthesisUtterance(brief);
      utter.lang = options.locale === "en-US" ? "en-US" : "zh-CN";
      utter.rate = 1.04;
      options.onStateChange?.("speaking");
      await new Promise<void>((resolve) => {
        utter.onend = () => resolve();
        utter.onerror = () => resolve();
        window.speechSynthesis.speak(utter);
      });
    } catch {
      // Ignore synthesis unsupported errors.
    } finally {
      if (myToken === playbackToken) {
        options.onStateChange?.("idle");
      }
    }
  }

  function stopStreamMeter(): void {
    if (rafId && typeof cancelAnimationFrame === "function") {
      cancelAnimationFrame(rafId);
      rafId = 0;
    }
    if (mediaStream) {
      for (const track of mediaStream.getTracks()) {
        track.stop();
      }
      mediaStream = null;
    }
  }

  function stopVoiceCapture(discard = false): void {
    captureToken += 1;
    if (recognition) {
      const rec = recognition;
      recognition = null;
      if (discard) {
        rec.onresult = null;
        rec.onend = null;
        rec.onerror = null;
      }
      try {
        if (discard) rec.abort();
        else rec.stop();
      } catch {
        // Ignore already stopped recognition.
      }
    }
    if (mediaRecorder && discard) mediaRecorder.onstop = null;
    if (mediaRecorder && mediaRecorder.state !== "inactive") {
      try {
        mediaRecorder.stop();
      } catch {
        // Ignore stop error.
      }
    }
    mediaRecorder = null;
    stopStreamMeter();
  }

  async function startVoiceCapture(options: {
    locale?: string;
    onInterimText: (text: string) => void;
    onFinalText: (text: string) => void;
    onAudioBlob: (blob: Blob, mimeType: string) => void;
    onLevel: (level: number) => void;
    onError: (code: string) => void;
  }): Promise<boolean> {
    interruptPlayback();
    stopVoiceCapture(true);
    const token = captureToken;

    const SpeechCtor = resolveSpeechRecognitionCtor();
    if (SpeechCtor) {
      try {
        const rec = new SpeechCtor();
        rec.lang = options.locale === "en-US" ? "en-US" : "zh-CN";
        rec.continuous = false;
        rec.interimResults = true;
        let latestText = "";
        let finalized = false;

        rec.onresult = (event) => {
          let interim = "";
          let finalTxt = "";
          for (let i = event.resultIndex; i < event.results.length; i += 1) {
            const res = event.results[i];
            const transcript = res?.[0]?.transcript ?? "";
            if (res?.isFinal) {
              finalTxt += transcript;
            } else {
              interim += transcript;
            }
          }
          if (interim.trim()) {
            latestText = interim.trim();
            options.onLevel(Math.min(1, 0.3 + interim.length * 0.02));
            options.onInterimText(latestText);
          }
          if (finalTxt.trim()) {
            finalized = true;
            latestText = finalTxt.trim();
            options.onLevel(0);
            options.onFinalText(latestText);
          }
        };
        rec.onerror = (ev) => {
          options.onLevel(0);
          if (ev.error && ev.error !== "aborted" && ev.error !== "no-speech") {
            options.onError(ev.error);
          }
        };
        rec.onend = () => {
          options.onLevel(0);
          if (!finalized && latestText.trim()) {
            options.onFinalText(latestText.trim());
          }
          recognition = null;
        };
        recognition = rec;
        rec.start();
        return true;
      } catch {
        recognition = null;
      }
    }

    if (
      typeof window !== "undefined" &&
      window.isSecureContext &&
      typeof navigator !== "undefined" &&
      navigator.mediaDevices &&
      typeof navigator.mediaDevices.getUserMedia === "function" &&
      typeof MediaRecorder !== "undefined"
    ) {
      try {
        const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
        if (token !== captureToken) {
          for (const track of stream.getTracks()) track.stop();
          return false;
        }
        mediaStream = stream;
        const ctx = ensureAudioContext();
        if (ctx) {
          const src = ctx.createMediaStreamSource(stream);
          const analyser = ctx.createAnalyser();
          analyser.fftSize = 256;
          src.connect(analyser);
          const buf = new Uint8Array(analyser.frequencyBinCount);
          const sample = () => {
            if (!mediaStream) return;
            analyser.getByteTimeDomainData(buf);
            let sum = 0;
            for (let i = 0; i < buf.length; i += 1) {
              const norm = ((buf[i] ?? 128) - 128) / 128;
              sum += norm * norm;
            }
            options.onLevel(Math.min(1, Math.sqrt(sum / buf.length) * 3.6));
            rafId = requestAnimationFrame(sample);
          };
          rafId = requestAnimationFrame(sample);
        }

        const chunks: BlobPart[] = [];
        const recorder = new MediaRecorder(stream);
        mediaRecorder = recorder;
        recorder.ondataavailable = (ev) => {
          if (ev.data && ev.data.size > 0) chunks.push(ev.data);
        };
        recorder.onstop = () => {
          options.onLevel(0);
          const mime = recorder.mimeType || "audio/webm";
          const blob = new Blob(chunks, { type: mime });
          stopStreamMeter();
          if (blob.size > 0) {
            options.onAudioBlob(blob, mime);
          }
        };
        recorder.start();
        return true;
      } catch (err) {
        if (token !== captureToken) return false;
        stopStreamMeter();
        options.onError(err instanceof Error ? err.message : "microphone_unavailable");
        return false;
      }
    }

    options.onError("speech_capture_unavailable");
    return false;
  }

  function dispose(): void {
    interruptPlayback();
    stopVoiceCapture(true);
    if (audioCtx) {
      audioCtx.close().catch(() => {});
      audioCtx = null;
    }
  }

  return {
    playPrelude,
    playSpokenReply,
    interruptPlayback,
    startVoiceCapture,
    stopVoiceCapture,
    dispose,
  };
}
