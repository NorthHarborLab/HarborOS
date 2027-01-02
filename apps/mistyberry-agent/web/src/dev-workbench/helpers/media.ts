const formats = new Map([
  ["mp4", "video/mp4"],
  ["webm", "video/webm"],
  ["ogv", "video/ogg"],
  ["m4a", "audio/mp4"],
  ["mp3", "audio/mpeg"],
  ["wav", "audio/wav"],
  ["ogg", "audio/ogg"],
  ["opus", "audio/ogg"],
  ["weba", "audio/webm"],
  ["flac", "audio/flac"],
]);

export const mediaAccept = [...formats.keys()].map((k) => "." + k).join(",");
export const mediaLimit = 32 * 1024 * 1024;

export function mediaType(name: string) {
  const dot = name.lastIndexOf(".");
  return dot < 0 ? undefined : formats.get(name.slice(dot + 1).toLowerCase());
}

export function matchesMediaHeader(type: string, bytes: Uint8Array) {
  const text = String.fromCharCode(...bytes.subarray(0, 12));
  switch (type) {
    case "video/mp4":
    case "audio/mp4":
      return text.slice(4, 8) === "ftyp";
    case "video/webm":
    case "audio/webm":
      return bytes[0] === 0x1a && bytes[1] === 0x45 && bytes[2] === 0xdf && bytes[3] === 0xa3;
    case "video/ogg":
    case "audio/ogg":
      return text.startsWith("OggS");
    case "audio/flac":
      return text.startsWith("fLaC");
    case "audio/wav":
      return text.startsWith("RIFF") && text.endsWith("WAVE");
    case "audio/mpeg":
      return text.startsWith("ID3") || (bytes[0] === 0xff && ((bytes[1] ?? 0) & 0xe0) === 0xe0);
    default:
      return false;
  }
}

// timeupdate 间隔可能长于选区。按媒体时钟与当前倍速估算剩余时间，等待解码时不推进。
export function watchSegmentEnd(
  player: EventTarget &
    Pick<HTMLMediaElement, "currentTime" | "paused" | "playbackRate" | "pause" | "seeking">,
  end: number,
) {
  const events = new AbortController();
  let timer: ReturnType<typeof setTimeout> | undefined;

  function cancel() {
    clearTimeout(timer);
    events.abort();
  }

  function schedule() {
    clearTimeout(timer);
    if (player.paused || player.seeking || player.playbackRate <= 0) return;
    const remaining = end - player.currentTime;
    if (remaining <= 0) {
      cancel();
      player.pause();
      player.currentTime = end;
      return;
    }
    timer = setTimeout(
      schedule,
      Math.min(60000, Math.max(4, (remaining * 1000) / player.playbackRate)),
    );
  }

  for (const name of ["playing", "seeked", "ratechange", "timeupdate"]) {
    player.addEventListener(name, schedule, { signal: events.signal });
  }
  player.addEventListener("waiting", () => clearTimeout(timer), { signal: events.signal });
  player.addEventListener(
    "pause",
    () => {
      if (player.paused) cancel();
    },
    { signal: events.signal },
  );
  schedule();
  return cancel;
}

export function elapsed(seconds: number) {
  if (!Number.isFinite(seconds) || seconds < 0) return "--:--";
  const ms = Math.round(seconds * 1000);
  const pad = (n: number) => String(Math.floor(n)).padStart(2, "0");
  return (
    pad(ms / 3600000) +
    ":" +
    pad((ms / 60000) % 60) +
    ":" +
    pad((ms / 1000) % 60) +
    "." +
    String(ms % 1000).padStart(3, "0")
  );
}

export function insertExcerpt(draft: string, note: string) {
  if (!note.trim()) throw new Error("请先输入内容或导入字幕");
  const result = (draft && !draft.endsWith("\n") ? draft + "\n" : draft) + note.trim();
  if (result.length > 64_000) throw new Error("合并后超过 64000 个字符，请缩短选区或草稿");
  return result;
}

function timestamp(s: string) {
  const m = /^(?:(\d{2,3}):)?([0-5]\d):([0-5]\d)[.,](\d{3})$/.exec(s);
  if (!m) throw new Error("无法识别字幕时间，请使用标准 SRT 或 WebVTT 文件");
  return Number(m[1] ?? 0) * 3600 + Number(m[2]) * 60 + Number(m[3]) + Number(m[4]) / 1000;
}

export function captionExcerpt(source: string, start: number, end: number) {
  if (!Number.isFinite(start) || !Number.isFinite(end) || start < 0 || start >= end)
    throw new Error("请先选择有效的时间范围");
  if (source.length > 1048576 || source.includes("\0"))
    throw new Error("请使用 1 MiB 以内的 UTF-8 字幕");
  const lines: string[] = [];
  let length = 0;
  for (const block of source
    .replace(/\r\n?/g, "\n")
    .replace(/^\ufeff/, "")
    .split(/\n[ \t]*\n+/)) {
    const rows = block.trim().split("\n");
    if (!rows[0] || /^(?:WEBVTT|NOTE|REGION|STYLE)(?:\s|$)/.test(rows[0])) continue;
    const i = rows[0].includes("-->") ? 0 : 1;
    const match = /^(\S+)[ \t]+-->[ \t]+(\S+)(?:[ \t].*)?$/.exec(rows[i] ?? "");
    if (!match) throw new Error("字幕格式不正确，请检查每段的起止时间");
    const from = timestamp(match[1] ?? ""),
      to = timestamp(match[2] ?? "");
    if (from >= to) throw new Error("字幕起止时间有误");
    if (from >= end || to <= start) continue;
    const text = rows
      .slice(i + 1)
      .join("\n")
      .trim();
    if (!text) continue;
    const line = "[" + elapsed(from) + " – " + elapsed(to) + "] " + text;
    length += line.length + (lines.length ? 1 : 0);
    if (length > 16000) throw new Error("字幕超过 16000 个字符，请缩短选区");
    lines.push(line);
  }
  if (!lines.length) throw new Error("选区没有相交的字幕");
  return lines.join("\n");
}

export async function captureFrame(video: HTMLVideoElement) {
  video.pause();
  const w = video.videoWidth,
    h = video.videoHeight;
  if (video.readyState < 2 || video.seeking || !w || !h || w * h > 33_177_600)
    throw new Error("请等待视频定位完成，画面最大支持 8K");
  const time = elapsed(video.currentTime).replace(/:/g, "-");
  const scale = Math.min(1, 1920 / Math.max(w, h));
  const canvas = document.createElement("canvas");
  canvas.width = Math.max(1, Math.round(w * scale));
  canvas.height = Math.max(1, Math.round(h * scale));
  const ctx = canvas.getContext("2d");
  if (!ctx) throw new Error("当前环境无法提取视频帧");
  ctx.drawImage(video, 0, 0, canvas.width, canvas.height);
  const blob = await new Promise<Blob | null>((resolve) =>
    canvas.toBlob(resolve, "image/jpeg", 0.92),
  );
  if (!blob || blob.type !== "image/jpeg" || !blob.size || blob.size > 4194304)
    throw new Error("无法生成 4 MiB 以内的 JPEG，请更换画面");
  return new File([blob], "frame-" + time + ".jpg", { type: blob.type });
}
