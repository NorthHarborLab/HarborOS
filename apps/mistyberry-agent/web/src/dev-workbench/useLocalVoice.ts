import { onBeforeUnmount, onMounted, ref, watch } from "vue";

interface LocalRecognizer {
  lang: string;
  processLocally: boolean;
  continuous: boolean;
  interimResults: boolean;
  onresult: (event: { resultIndex: number; results: SpeechRecognitionResultList }) => void;
  onerror: (event: { error: string }) => void;
  onend: () => void;
  abort(): void;
  start(track: MediaStreamTrack): void;
  stop(): void;
}
type Options = { langs: string[]; processLocally: true };
interface SpeechApi {
  new (): LocalRecognizer;
  available?(options: Options): Promise<string>;
  install?(options: Options): Promise<boolean>;
}

function speechApi() {
  const browser = window as Window & {
    SpeechRecognition?: SpeechApi;
    webkitSpeechRecognition?: SpeechApi;
  };
  return browser.SpeechRecognition ?? browser.webkitSpeechRecognition;
}

export function useLocalVoice(
  onFile: (file: File) => void,
  onWords: (words: string) => void,
  onIssue: (text: string) => void,
) {
  const mode = ref<
    "idle" | "checking" | "listening" | "requesting" | "recording" | "stopping" | "installing"
  >("idle");
  const lang = ref("zh-CN");
  const downloadable = ref("");
  const seconds = ref(0);
  let generation = 0;
  let stream: MediaStream | undefined;
  let recorder: MediaRecorder | undefined;
  let recognizer: LocalRecognizer | undefined;
  let timer: number | undefined;
  let deadline: number | undefined;
  const interrupted = "麦克风已断开，未完成的内容已丢弃。请检查设备和权限后重试";

  function releaseMicrophone() {
    stream?.getTracks().forEach((track) => {
      track.onended = null;
      track.stop();
    });
    stream = undefined;
  }

  function clear() {
    generation++;
    downloadable.value = "";
    window.clearInterval(timer);
    window.clearTimeout(deadline);
    const previous = recognizer;
    recognizer = undefined;
    const media = recorder;
    recorder = undefined;
    releaseMicrophone();
    mode.value = "idle";
    if (media?.state === "recording") media.stop();
    previous?.abort();
  }

  function fail(message: string) {
    clear();
    onIssue(message);
  }

  function startClock() {
    seconds.value = 0;
    timer = window.setInterval(() => seconds.value++, 1000);
    deadline = window.setTimeout(finish, 120000);
  }

  function finish() {
    if (mode.value !== "listening" && mode.value !== "recording") return;
    if (stream?.getAudioTracks()[0]?.readyState !== "live") {
      fail(interrupted);
      return;
    }
    window.clearInterval(timer);
    window.clearTimeout(deadline);
    mode.value = "stopping";
    deadline = window.setTimeout(() => fail("结束超时，已关闭麦克风"), 5000);
    try {
      recognizer?.stop();
      recorder?.stop();
      releaseMicrophone();
    } catch {
      fail("无法完成录制，已关闭麦克风");
    }
  }

  async function microphone(id: number) {
    mode.value = "requesting";
    const input = await navigator.mediaDevices.getUserMedia({ audio: true, video: false });
    if (id !== generation) {
      input.getTracks().forEach((track) => track.stop());
      return;
    }
    stream = input;
    const track = input.getAudioTracks()[0];
    if (!track || track.readyState !== "live") {
      fail(interrupted);
      return;
    }
    track.onended = () => {
      if (id === generation && mode.value !== "stopping") fail(interrupted);
    };
    return { input, track };
  }

  async function record() {
    if (mode.value !== "idle") return;
    onIssue("");
    if (!navigator.mediaDevices?.getUserMedia || typeof MediaRecorder === "undefined") {
      onIssue("请使用允许麦克风的安全浏览器环境，或选择音频文件");
      return;
    }
    const mimeType = ["audio/webm;codecs=opus", "audio/ogg;codecs=opus", "audio/mp4"].find((type) =>
      MediaRecorder.isTypeSupported(type),
    );
    if (!mimeType) {
      onIssue("当前浏览器没有可用的录音编码器");
      return;
    }
    const id = ++generation;
    try {
      const source = await microphone(id);
      if (!source || id !== generation) return;
      const active = (recorder = new MediaRecorder(source.input, {
        mimeType,
        audioBitsPerSecond: 96000,
      }));
      const chunks: Blob[] = [];
      let size = 0;
      active.ondataavailable = ({ data }) => {
        if (id !== generation || !data.size) return;
        size += data.size;
        if (size > 8388608) {
          fail("录音超过 8 MiB，已丢弃");
          return;
        }
        chunks.push(data);
      };
      active.onerror = () => {
        if (id === generation) fail("录音失败，请检查麦克风");
      };
      active.onstop = () => {
        if (id !== generation) return;
        const intentional = mode.value === "stopping";
        clear();
        if (!intentional || !size) {
          onIssue("未取得完整录音，请重新录制");
          return;
        }
        const suffix = mimeType.startsWith("audio/mp4")
          ? "m4a"
          : mimeType.startsWith("audio/ogg")
            ? "ogg"
            : "weba";
        onFile(new File(chunks, "voice-" + Date.now() + "." + suffix, { type: mimeType }));
      };
      active.start(1000);
      mode.value = "recording";
      startClock();
    } catch {
      if (id === generation) fail("录音不可用，请检查设备和浏览器麦克风授权");
    }
  }

  async function dictate(install = false) {
    if (mode.value !== "idle") return;
    // Consume the last check synchronously so install stays in the user's click.
    const canInstall = downloadable.value === lang.value;
    downloadable.value = "";
    onIssue("");
    const api = speechApi();
    const options: Options = { langs: [lang.value], processLocally: true };
    if (!api?.available || !("processLocally" in api.prototype)) {
      onIssue("浏览器无法本机听写，可改用录音或手工输入");
      return;
    }
    const id = ++generation;
    mode.value = install ? "installing" : "checking";
    deadline = window.setTimeout(
      () => fail(install ? "语言包安装尚未确认，请稍后重试本机听写" : "本机语言包检查超时"),
      install ? 60000 : 10000,
    );
    try {
      if (install) {
        if (!canInstall || !api.install || !(await api.install(options))) throw new Error();
        if (id !== generation) return;
        window.clearTimeout(deadline);
        mode.value = "idle";
        return;
      }
      const status = await api.available(options);
      if (id !== generation) return;
      window.clearTimeout(deadline);
      if (status !== "available") {
        fail(
          status === "downloading"
            ? "语言包正在下载，完成后请重试"
            : "当前语言缺少本机听写支持，未开启麦克风",
        );
        if (status === "downloadable" && api.install) downloadable.value = lang.value;
        return;
      }
      const local = new api();
      local.lang = lang.value;
      local.continuous = true;
      local.interimResults = false;
      local.processLocally = true;
      if (!local.processLocally) throw new Error();
      let finalIndex = 0;
      local.onresult = ({ resultIndex, results }) => {
        if (id !== generation) return;
        for (let i = Math.max(resultIndex, finalIndex); i < results.length; i++) {
          const result = results[i];
          if (!result?.isFinal || !result[0]?.transcript) continue;
          finalIndex = i + 1;
          onWords(result[0].transcript);
        }
      };
      local.onend = () => {
        if (id !== generation) return;
        recognizer = undefined;
        clear();
        if (!finalIndex) onIssue("没有识别到语音，请重试");
      };
      local.onerror = () => {
        if (id === generation) fail("本机听写失败，请检查语言包与麦克风权限");
      };
      const source = await microphone(id);
      if (!source || id !== generation) return;
      recognizer = local;
      local.start(source.track);
      mode.value = "listening";
      startClock();
    } catch {
      if (id === generation)
        fail(install ? "浏览器未能安装语言包" : "无法启用本机听写，请手工输入或选择字幕");
    }
  }

  function hide() {
    if (document.hidden) clear();
  }
  watch(lang, clear, { flush: "sync" });
  onMounted(() => {
    document.addEventListener("visibilitychange", hide);
    window.addEventListener("pagehide", clear);
  });
  onBeforeUnmount(() => {
    document.removeEventListener("visibilitychange", hide);
    window.removeEventListener("pagehide", clear);
    clear();
  });
  return { mode, seconds, lang, downloadable, clear, dictate, record, finish };
}
