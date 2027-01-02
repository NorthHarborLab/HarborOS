import { shallowReactive } from "vue";
import type {
  DesktopDevAttachment,
  DesktopDevAttachmentTarget,
  DesktopDevEngineKind,
} from "@mistyberry/desktop-sdk";
import { tAgent } from "../agentLocale";
import { mediaType } from "./media";
import {
  documentKind,
  downloadFile,
  fileName,
  matchesTarget,
  uploadFile,
  type AttachmentApi,
  type DraftAttachment,
} from "./attachments";

let sequence = 0;

export function newAttachment(
  source: File | DesktopDevAttachment,
  destination: DesktopDevEngineKind,
  model: string,
): DraftAttachment {
  const stored = "attachmentId" in source;
  const name = stored ? source.relativePath : fileName(source);
  const image =
    /\.(?:png|jpe?g|webp)$/iu.test(name) ||
    (!stored && /^image\/(?:png|jpeg|webp)$/iu.test(source.type));
  return shallowReactive<DraftAttachment>({
    key: ++sequence,
    name,
    size: source.size,
    destination,
    model,
    progress: 0,
    phase: stored ? "prepare" : "upload",
    file: stored ? undefined : source,
    row: stored ? source : undefined,
    image: image && !stored && source.size <= 3145728 ? source : undefined,
  });
}

export function sizeLabel(n: number) {
  if (n < 1024) return n + " B";
  return n < 1048576 ? Math.ceil(n / 1024) + " KiB" : (n / 1048576).toFixed(1) + " MiB";
}

async function defaultTarget(
  item: DraftAttachment,
  row: DesktopDevAttachment,
  api: AttachmentApi,
  workspace: string,
  signal: AbortSignal,
): Promise<DesktopDevAttachmentTarget | undefined> {
  const attachmentId = row.attachmentId;
  if (item.image || /\.(?:png|jpe?g|webp)$/iu.test(item.name))
    return { attachmentId, kind: "image" };
  const kind = documentKind(item.name);
  if (!kind) return { attachmentId, kind: "text" };
  const index = await api.inspectAttachment(workspace, attachmentId);
  signal.throwIfAborted();
  if (kind !== index.kind || !index.count)
    throw new Error(tAgent("文档没有可读内容", "No readable content"));
  item.index = index;
  switch (kind) {
    case "word":
      return { attachmentId, kind };
    case "pdf":
      return index.count <= 10
        ? { attachmentId, kind, startLine: 1, endLine: index.count }
        : undefined;
    case "archive":
      return index.sections.length === 1
        ? { attachmentId, kind, section: index.sections[0] }
        : undefined;
    case "sheet":
      return;
  }
}

// Keep all writes on the originating card. A response can never append to another draft.
export async function prepareAttachment(
  item: DraftAttachment,
  api: AttachmentApi,
  workspaceId: string,
  signal: AbortSignal,
  selection?: DesktopDevAttachmentTarget,
) {
  signal.throwIfAborted();
  const transfer = {
    api,
    workspaceId,
    signal,
    progress(done: number, total: number) {
      if (!signal.aborted) item.progress = Math.round((100 * done) / total);
    },
  };
  item.issue = undefined;
  item.preview = undefined;
  item.target = selection;
  try {
    if (!item.row && item.file) {
      item.phase = "upload";
      if (!item.size || item.size > 33554432)
        throw new Error(tAgent("单文件需为 1 字节至 32 MiB", "File must be 1 byte to 32 MiB"));
      const row = await uploadFile(item.file, transfer);
      signal.throwIfAborted();
      item.row = row;
    }
    const row = item.row;
    if (!row?.ready)
      throw new Error(tAgent("请重选原件续传", "Select the original file to resume"));
    item.phase = "prepare";
    if (mediaType(item.name))
      throw new Error(
        tAgent(
          "原件已保存，请从附件管理提取画面或字幕",
          "Saved privately. Extract frames or subtitles in Manage attachments.",
        ),
      );
    if (row.size > 4194304)
      throw new Error(
        tAgent(
          "已保存到私有存储。请选择不超过 4 MiB 的文件发送",
          "Saved privately. Choose a file up to 4 MiB to send.",
        ),
      );
    const target = selection ?? (await defaultTarget(item, row, api, workspaceId, signal));
    signal.throwIfAborted();
    if (!target) {
      item.phase = "select";
      return;
    }
    if (target.kind === "image" && item.size > 3145728)
      throw new Error(tAgent("图片不能超过 3 MiB", "Images must be 3 MiB or less"));
    item.target = target;
    const preview = await api.previewAttachment(workspaceId, target);
    signal.throwIfAborted();
    if (!matchesTarget(row, target, preview) || !preview.reference.revision)
      throw new Error(
        tAgent("文件或选区已变化，请重新添加", "File or selection changed. Attach it again."),
      );
    if (target.kind === "image") {
      const data = item.file ?? (await downloadFile(row, transfer));
      signal.throwIfAborted();
      const blob = new Blob([data], { type: preview.mimeType });
      const url = URL.createObjectURL(blob);
      try {
        const image = new Image();
        image.src = url;
        await image.decode();
      } catch {
        throw new Error(
          tAgent("图片无法解码，请更换原件", "Cannot decode this image. Choose a different one."),
        );
      } finally {
        URL.revokeObjectURL(url);
      }
      signal.throwIfAborted();
      item.image = blob;
    }
    item.file = undefined;
    item.preview = preview;
    item.phase = "ready";
  } catch (error) {
    if (signal.aborted) return;
    if (
      item.target &&
      item.target.kind !== "image" &&
      (error as { status?: number })?.status === 400
    ) {
      item.phase = "select";
      item.issue = tAgent(
        "请选取可读的文本范围，每项最多 16000 字符",
        "Choose a readable excerpt of up to 16,000 characters",
      );
    } else {
      item.phase = "failed";
      item.issue =
        error instanceof Error && error.message
          ? error.message
          : tAgent("附件处理失败", "Unable to prepare attachment");
    }
  }
}
