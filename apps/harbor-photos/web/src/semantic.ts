import { sha256 } from "@noble/hashes/sha2.js";
import { bytesToHex } from "@noble/hashes/utils.js";

export const modelSize = 190951944;
export const modelDigest = "bd75faefa22160d592a6de6edb8c7f8f9eaa2460bf1faa490cc5885dbafb5ed8";
const partSize = 131072;
export const categories = [
  ["猫", "Cats"],
  ["狗", "Dogs"],
  ["鸟", "Birds"],
  ["马", "Horses"],
  ["熊猫", "Pandas"],
  ["昆虫", "Insects"],
  ["花朵", "Flowers"],
  ["树木", "Trees"],
  ["高山", "Mountains"],
  ["大海", "Sea"],
  ["河流", "Rivers"],
  ["雪景", "Snow"],
  ["日落", "Sunsets"],
  ["夜景", "Night"],
  ["街道", "Streets"],
  ["建筑", "Buildings"],
  ["室内", "Indoors"],
  ["汽车", "Cars"],
  ["自行车", "Bicycles"],
  ["火车", "Trains"],
  ["飞机", "Airplanes"],
  ["船", "Boats"],
  ["食物", "Food"],
  ["饮料", "Drinks"],
  ["书籍", "Books"],
  ["屏幕截图", "Screenshots"],
  ["文件", "Documents"],
  ["人物", "People"],
] as const;

export type DownloadError = "conflict" | "invalid" | "network" | "storage";

export function indexStatus(value: unknown) {
  if (value == null) return;
  if (
    typeof value !== "object" ||
    !("ticket" in value) ||
    typeof value.ticket !== "string" ||
    !/^-?\d{1,19}$/.test(value.ticket) ||
    !("phase" in value) ||
    (value.phase !== "active" && value.phase !== "building" && value.phase !== "backup") ||
    !("ready" in value) ||
    typeof value.ready !== "number" ||
    !Number.isSafeInteger(value.ready) ||
    !("total" in value) ||
    typeof value.total !== "number" ||
    !Number.isSafeInteger(value.total) ||
    value.ready < 0 ||
    value.ready > value.total
  )
    throw Error("index");
  const unreadable = "unreadable" in value ? value.unreadable : 0;
  if (typeof unreadable !== "number" || !Number.isSafeInteger(unreadable) || unreadable < 0)
    throw Error("index");
  return {
    ticket: value.ticket,
    phase: value.phase,
    ready: value.ready,
    total: value.total,
    unreadable,
  };
}

export function modelStatus(value: unknown) {
  if (
    !value ||
    typeof value !== "object" ||
    !("installed" in value) ||
    typeof value.installed !== "boolean" ||
    !("enabled" in value) ||
    typeof value.enabled !== "boolean" ||
    !("offset" in value) ||
    typeof value.offset !== "number" ||
    !Number.isSafeInteger(value.offset) ||
    value.offset < 0 ||
    value.offset >= modelSize ||
    value.offset % partSize !== 0 ||
    (value.installed && value.offset !== 0)
  )
    throw Error("status");
  return {
    installed: value.installed,
    enabled: value.enabled,
    offset: value.offset,
    index: indexStatus("index" in value ? value.index : null),
  };
}

// 每批都等待服务端确认。暂停时允许当前批次落盘，下一次从私库断点继续。
export async function downloadModel(
  signal: AbortSignal,
  action: (name: "status" | "download", extra?: { offset: number }) => Promise<unknown>,
  progress: (status: ReturnType<typeof modelStatus>) => void,
): Promise<DownloadError | undefined> {
  if (signal.aborted) return;
  let status = modelStatus(await action("status"));
  progress(status);
  while (!status.installed && !signal.aborted) {
    let failure: DownloadError = "network";
    try {
      const result = await action("download", { offset: status.offset });
      if (result && typeof result === "object" && "error" in result && result.error) {
        const code = result.error;
        if (code === "conflict" || code === "invalid" || code === "storage") failure = code;
      } else {
        const next = modelStatus(result);
        if (next.installed || next.offset > status.offset) {
          progress(next);
          status = next;
          continue;
        }
        failure = "conflict";
      }
    } catch {
      // 响应超时后最后一批可能已提交，只读一次状态，不盲目重试。
    }
    if (signal.aborted) return;
    status = modelStatus(await action("status"));
    progress(status);
    return status.installed ? undefined : failure;
  }
}

// 先在浏览器确认选中的是预期模型，避免误将个人文件当作权重上传。
export async function verifyModel(file: Blob, signal: AbortSignal) {
  if (file.size !== modelSize) throw Error("size");
  const hash = sha256.create();
  for (let pos = 0; pos < file.size; pos += 1048576) {
    signal.throwIfAborted();
    hash.update(new Uint8Array(await file.slice(pos, pos + 1048576).arrayBuffer()));
  }
  if (bytesToHex(hash.digest()) !== modelDigest) throw Error("digest");
}

export async function sendParts(
  file: Blob,
  start: number,
  signal: AbortSignal,
  send: (offset: number, data: string) => Promise<number>,
  progress: (position: number) => void,
) {
  if (!Number.isSafeInteger(start) || start < 0 || start >= file.size || start % partSize !== 0)
    throw Error("offset");
  let pos = start;
  while (pos < file.size) {
    signal.throwIfAborted();
    const chunk = new Uint8Array(await file.slice(pos, pos + partSize).arrayBuffer());
    let raw = "";
    for (let i = 0; i < chunk.length; i += 16384)
      raw += String.fromCharCode(...chunk.subarray(i, i + 16384));
    signal.throwIfAborted();
    const next = await send(pos, btoa(raw));
    if (next !== pos + chunk.length) throw Error("part");
    pos = next;
    progress(pos);
  }
}
