import { sha256 } from "@noble/hashes/sha2.js";
import { bytesToHex } from "@noble/hashes/utils.js";
import type {
  DesktopDevWorkspaceFile,
  DesktopDevAttachmentPart,
  DesktopDevAttachment,
  DesktopDevAttachmentReference,
  DesktopDevAttachmentTarget,
  DesktopDevAttachmentPreview,
  DesktopDevEngineKind,
  DesktopDevWorkbench,
} from "@harbor/desktop-sdk";

export type DocumentDecision = Parameters<DesktopDevWorkbench["approveDocument"]>[2];

export function sheetDocumentTarget(
  attachmentId: string,
  section: string,
  input: string,
): DesktopDevAttachmentTarget | undefined {
  const cells = input.trim();
  if (!section || !/^[A-Za-z]{1,3}[1-9]\d{0,6}(?::[A-Za-z]{1,3}[1-9]\d{0,6})?$/u.test(cells))
    return;
  return { attachmentId, kind: "sheet", section, cells: cells.toUpperCase() };
}

export function attachmentTransfer(event: ClipboardEvent | DragEvent) {
  const transfer = "clipboardData" in event ? event.clipboardData : event.dataTransfer;
  if (!transfer?.files.length) return;
  event.preventDefault();
  // The surrounding chat also accepts files. Only the innermost picker handles this event.
  event.stopPropagation();
  return transfer;
}

export function textDocumentTarget(
  attachmentId: string,
  first: string,
  last: string,
): DesktopDevAttachmentTarget | undefined {
  if (!first && !last) return { attachmentId, kind: "text" };
  if (
    !/^[1-9]\d{0,6}$/u.test(first) ||
    !/^[1-9]\d{0,6}$/u.test(last) ||
    Number(first) > Number(last) ||
    Number(last) > 4194305
  )
    return;
  return { attachmentId, kind: "text", startLine: Number(first), endLine: Number(last) };
}
export type AttachmentApi = Pick<
  DesktopDevWorkbench,
  | "inspectAttachment"
  | "listAttachments"
  | "beginAttachment"
  | "uploadAttachmentPart"
  | "downloadAttachmentPart"
  | "cancelAttachment"
  | "completeAttachment"
  | "previewAttachment"
>;
export type DraftAttachment = {
  reference: DesktopDevAttachmentReference;
  destination: DesktopDevEngineKind;
  model: string;
  label: string;
  characters: number;
  imageBytes: number;
};
type Transfer = {
  api: AttachmentApi;
  workspaceId: string;
  signal: AbortSignal;
  progress: (index: number, total: number) => void;
};

export function attachmentSize(files: readonly DraftAttachment[] = []) {
  return files.reduce((sum, file) => sum + file.characters, 0);
}
export function checkAttachments(
  files: readonly DraftAttachment[],
  engine: DesktopDevEngineKind,
  model: string | undefined,
  inputs: readonly string[] | undefined,
  characters: number,
) {
  if (files.length > 4) return "每轮最多 4 项附件";
  if (files.some((file) => file.destination !== engine)) return "目标引擎已变化，请重新确认附件";
  if (files.some((file) => !model || file.model !== model))
    return "目标模型已变化，请移除并重新确认附件";
  if (files.some((file) => file.reference.kind === "image") && !inputs?.includes("image"))
    return "请选择支持图片的模型";
  if (files.reduce((sum, file) => sum + Math.ceil(file.imageBytes / 3) * 4, 0) > 4194304)
    return "图片合计不能超过 3 MiB";
  if (attachmentSize(files) + characters > 32000)
    return "附件文本与其他引用合计不能超过 32000 个字符";
  return "";
}
export function documentKind(path: string) {
  switch (path.split(".").at(-1)?.toLowerCase()) {
    case "xlsx":
      return "sheet";
    case "docx":
      return "word";
    case "pdf":
      return "pdf";
    case "zip":
      return "archive";
    default:
      return undefined;
  }
}
export function matchesTarget(
  row: DesktopDevAttachment,
  target: DesktopDevAttachmentTarget,
  result: DesktopDevAttachmentPreview,
) {
  const actual = result.reference;
  return (
    row.attachmentId === target.attachmentId &&
    row.relativePath === result.relativePath &&
    row.size === result.size &&
    actual.attachmentId === row.attachmentId &&
    actual.kind === target.kind &&
    (actual.section ?? null) === (target.section ?? null) &&
    (actual.cells ?? null) === (target.cells ?? null) &&
    (actual.startLine ?? null) === (target.startLine ?? null) &&
    (actual.endLine ?? null) === (target.endLine ?? null)
  );
}
export function attachmentLabel(
  path: string,
  target: Omit<DesktopDevAttachmentTarget, "attachmentId">,
) {
  const label = (target.kind === "image" ? "图片 " : "附件 ") + path;
  const name = target.section ? " · " + target.section : "";
  if (target.cells) return label + name + " · " + target.cells;
  if (!target.startLine) return label + name;
  const unit = target.kind === "word" ? "段" : target.kind === "pdf" ? "页" : "L";
  return label + name + " · " + unit + target.startLine + "–" + unit + target.endLine;
}
export function eventAttachments(raw: unknown) {
  if (!Array.isArray(raw)) return [];
  return raw
    .slice(0, 4)
    .flatMap((item) =>
      item &&
      typeof item.relativePath === "string" &&
      ["image", "text", "sheet", "word", "archive", "pdf"].includes(item.kind)
        ? [attachmentLabel(item.relativePath, item)]
        : [],
    );
}
export function fileName(file: File) {
  return (file.webkitRelativePath || file.name).normalize("NFC");
}
export function digest(bytes: Uint8Array) {
  return bytesToHex(sha256(bytes)).toUpperCase();
}
function base64(bytes: Uint8Array) {
  let binary = "";
  for (let i = 0; i < bytes.length; i += 8192)
    binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(binary);
}
export async function uploadFile(file: File, { api, workspaceId, signal, progress }: Transfer) {
  signal.throwIfAborted();
  if (!file.size || file.size > 33554432) throw new Error("单文件需为 1 字节至 32 MiB");
  const relativePath = fileName(file);
  const bytes = new Uint8Array(await file.arrayBuffer());
  const sha256 = digest(bytes);
  signal.throwIfAborted();
  const upload = await api.beginAttachment(workspaceId, { relativePath, size: file.size, sha256 });
  const { attachmentId, partSize } = upload;
  const count = Math.ceil(file.size / partSize);
  function verify(row: DesktopDevAttachment) {
    if (
      row.attachmentId !== attachmentId ||
      row.sha256 !== sha256 ||
      row.relativePath !== relativePath ||
      row.size !== file.size ||
      row.partSize !== 262144
    )
      throw new Error("上传收据与原件不符");
  }
  verify(upload);
  signal.throwIfAborted();
  if (upload.ready) return upload;
  const done = new Set(upload.uploaded);
  progress(done.size, count);
  for (let index = 0; index < count; index++) {
    if (done.has(index)) continue;
    signal.throwIfAborted();
    const part = await api.uploadAttachmentPart(
      workspaceId,
      attachmentId,
      index,
      base64(bytes.subarray(index * partSize, (index + 1) * partSize)),
    );
    signal.throwIfAborted();
    verify(part);
    if (!part.uploaded.includes(index)) throw new Error("分片未确认，请重试");
    done.add(index);
    progress(done.size, count);
  }
  signal.throwIfAborted();
  const ready = await api.completeAttachment(workspaceId, attachmentId);
  signal.throwIfAborted();
  verify(ready);
  if (!ready.ready) throw new Error("附件仍在校验，请稍后刷新");
  return ready;
}
export async function downloadFile(
  row: DesktopDevAttachment,
  { api, workspaceId, signal, progress }: Transfer,
) {
  if (!row.ready) throw new Error("文件尚不可用");
  return checkedDownload(row, signal, progress, (index) =>
    api.downloadAttachmentPart(workspaceId, row.attachmentId, index),
  );
}

export async function downloadWorkspaceFile(
  row: DesktopDevWorkspaceFile,
  api: Pick<DesktopDevWorkbench, "downloadWorkspacePart">,
  workspaceId: string,
  signal: AbortSignal,
  progress: Transfer["progress"],
) {
  return checkedDownload(row, signal, progress, async (index) => {
    const hash = row.hashes[index];
    if (!hash) throw new Error("缺少分片摘要");
    const piece = await api.downloadWorkspacePart(workspaceId, row.relativePath, index, hash);
    if (piece.sha256 !== hash) throw new Error("文件已变更，请重新检查");
    return piece;
  });
}

async function checkedDownload(
  row: Pick<DesktopDevAttachment, "partSize" | "size" | "sha256">,
  signal: AbortSignal,
  progress: Transfer["progress"],
  read: (index: number) => Promise<DesktopDevAttachmentPart>,
) {
  if (row.partSize !== 262144 || row.size <= 0 || row.size > 33554432)
    throw new Error("文件尚不可用");
  const count = Math.ceil(row.size / row.partSize);
  const bytes = new Uint8Array(row.size);
  for (let index = 0; index < count; index++) {
    signal.throwIfAborted();
    const part = await read(index);
    signal.throwIfAborted();
    const data = Uint8Array.from(atob(part.content), (ch) => ch.charCodeAt(0));
    const start = index * row.partSize;
    if (
      index !== part.index ||
      data.length !== Math.min(row.partSize, row.size - start) ||
      digest(data) !== part.sha256
    )
      throw new Error("分片校验失败");
    bytes.set(data, start);
    progress(index + 1, count);
  }
  if (digest(bytes) !== row.sha256) throw new Error("文件摘要不符，已停止下载");
  return bytes;
}

export function saveDownload(relativePath: string, raw: Uint8Array<ArrayBuffer>) {
  const url = URL.createObjectURL(new Blob([raw], { type: "application/octet-stream" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = relativePath.split("/").at(-1)!;
  try {
    link.click();
  } finally {
    setTimeout(() => URL.revokeObjectURL(url), 30000);
  }
}
