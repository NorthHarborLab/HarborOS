import { onBeforeUnmount, ref } from "vue";
import { agentFeedback, tFeedback } from "./agentFeedback";
import { saveDownload } from "./helpers/attachments";

export function useBrowserRecording() {
  const available =
    typeof MediaRecorder !== "undefined" &&
    typeof HTMLCanvasElement.prototype.captureStream === "function" &&
    MediaRecorder.isTypeSupported("video/webm");
  const recording = ref(false);
  let stream: MediaStream | undefined, recorder: MediaRecorder | undefined;
  let chunks: Blob[] = [];
  let bytes = 0;
  let disposed = false;
  let generation = 0;
  function discard() {
    generation++;
    if (recorder && recorder.state !== "inactive") recorder.stop();
    stream?.getTracks().forEach((t) => t.stop());
    stream = undefined;
    recorder = undefined;
    chunks = [];
    bytes = 0;
    recording.value = false;
  }
  function start(canvas: HTMLCanvasElement) {
    if (!available || recording.value || disposed) return;
    discard();
    const id = generation;
    try {
      stream = canvas.captureStream(4);
      const current = new MediaRecorder(stream, {
        mimeType: "video/webm",
        videoBitsPerSecond: 900000,
      });
      recorder = current;
      current.ondataavailable = (event) => {
        if (id !== generation || !event.data.size) return;
        bytes += event.data.size;
        if (bytes > 24 * 1024 * 1024) {
          discard();
          void agentFeedback.tip.warning(tFeedback("recordingTooLarge"));
          return;
        }
        chunks.push(event.data);
      };
      current.onerror = () => {
        if (id !== generation) return;
        discard();
        void agentFeedback.tip.error(tFeedback("recordingFailed"));
      };
      current.onstop = async () => {
        if (id !== generation || disposed) return;
        const blob = new Blob(chunks, { type: "video/webm" });
        const data = new Uint8Array(await blob.arrayBuffer());
        if (id !== generation || disposed) return;
        discard();
        if (data.length) {
          saveDownload("browser-recording.webm", data);
          void agentFeedback.tip.success(tFeedback("recordingSaved"));
        } else {
          void agentFeedback.tip.info(tFeedback("recordingEmpty"));
        }
      };
      current.start(1000);
      recording.value = true;
    } catch {
      discard();
      void agentFeedback.tip.error(tFeedback("recordingUnavailable"));
    }
  }
  function save() {
    if (recorder?.state === "recording") recorder.stop();
  }
  onBeforeUnmount(() => {
    disposed = true;
    discard();
  });
  return { available, recording, start, save, discard };
}
