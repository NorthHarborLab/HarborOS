import { describe, it, expect, vi } from "vitest";
import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import DocumentSelection from "../components/DocumentSelection.vue";
import {
  checkAttachments,
  attachmentTransfer,
  attachmentLabel,
  sheetDocumentTarget,
  textDocumentTarget,
  documentKind,
  matchesTarget,
  downloadWorkspaceFile,
  downloadFile,
  uploadFile,
  digest,
  type AttachmentApi,
  type DraftAttachment,
} from "./attachments";
const size = 262145;
const source = new Uint8Array(size);
source[size - 1] = 65;
const row = {
  attachmentId: "123",
  relativePath: "text.md",
  size,
  sha256: digest(source),
  ready: false,
  uploaded: [0],
  partSize: 262144,
  expiresAt: "2026-12-25T15:44:00Z",
};
function fixture() {
  const controller = new AbortController();
  const ready = { ...row, ready: true, uploaded: [0, 1] };
  const api: AttachmentApi = {
    beginAttachment: vi.fn(async () => row),
    uploadAttachmentPart: vi.fn(async () => ({ ...ready, ready: false })),
    completeAttachment: vi.fn(async () => ready),
    cancelAttachment: vi.fn(),
    listAttachments: vi.fn(),
    inspectAttachment: vi.fn(),
    previewAttachment: vi.fn(),
    downloadAttachmentPart: vi.fn(async (_ws: string, _id: string, index: number) => {
      const part = source.slice(index * 262144, (index + 1) * 262144);
      return { index, sha256: digest(part), content: Buffer.from(part).toString("base64") };
    }),
  };
  return {
    controller,
    ready,
    api,
    transfer: { workspaceId: "123", signal: controller.signal, api, progress: vi.fn() },
  };
}
describe("私有附件", () => {
  it("保留 Excel 最后一列和最后一行的完整坐标，拒绝多余字符", () => {
    const cells = "XFD1048575:XFD1048576";
    expect(sheetDocumentTarget("123", "销售", cells.toLowerCase())).toEqual({
      attachmentId: "123",
      kind: "sheet",
      section: "销售",
      cells,
    });
    expect(sheetDocumentTarget("123", "销售", "  b2  ")?.cells).toBe("B2");
    for (const value of [cells + "0", cells + "Z", "A1:B2:C3", "A0", "A1:"]) {
      expect(sheetDocumentTarget("123", "销售", value)).toBeUndefined();
    }
  });
  it.each(["paste", "drop"])("只处理当前 %s 文件事件，不吞文本或去重后续文件", (type) => {
    const file = new File(["example"], "sheet.xlsx");
    function transfer(files: File[]) {
      const event = new Event(type, { bubbles: true, cancelable: true }) as
        | ClipboardEvent
        | DragEvent;
      Object.defineProperty(event, type === "paste" ? "clipboardData" : "dataTransfer", {
        value: { files },
      });
      const result = attachmentTransfer(event);
      expect(event.defaultPrevented).toBe(!!files.length);
      expect(event.cancelBubble).toBe(!!files.length);
      return result?.files;
    }
    expect(transfer([])).toBeUndefined();
    expect(transfer([file])).toEqual([file]);
    expect(transfer([file])).toEqual([file]);
  });
  it.each([16000, 8000])(
    "附件和文档审批输入框允许完整选区并保留多余字符以供纠正（%i）",
    async (limit) => {
      const html = await renderToString(
        createSSRApp({
          render: () =>
            h(DocumentSelection, {
              attachmentId: row.attachmentId,
              index: { kind: "sheet", sections: ["销售"], count: 1 },
              busy: false,
              limit,
            }),
        }),
      );
      expect(html).toContain("单元格范围");
      expect(html).not.toMatch(/<input[^>]*maxlength=/u);
    },
  );
  it("仅交付与已确认的工作区清单逐片匹配的文件", async () => {
    const { api, controller } = fixture();
    const hashes = [digest(source.slice(0, 262144)), digest(source.slice(262144))];
    const downloadWorkspacePart = vi.fn(async (ws: string, path: string, index: number) =>
      api.downloadAttachmentPart(ws, path, index),
    );
    const read = () =>
      downloadWorkspaceFile(
        { ...row, hashes },
        { downloadWorkspacePart },
        "123",
        controller.signal,
        vi.fn(),
      );
    expect(digest(await read())).toBe(row.sha256);
    expect(downloadWorkspacePart).toHaveBeenLastCalledWith("123", row.relativePath, 1, hashes[1]);
    hashes[1] = row.sha256;
    await expect(read()).rejects.toThrow("文件已变更");
    controller.abort();
    await expect(read()).rejects.toThrow();
  });
  it("文档请求只预览明确的文本范围，错误行号不回退到全文", () => {
    expect(textDocumentTarget("123", "", "")).toEqual({ attachmentId: "123", kind: "text" });
    expect(textDocumentTarget("123", "2", "4")).toEqual({
      attachmentId: "123",
      kind: "text",
      startLine: 2,
      endLine: 4,
    });
    for (const [first, last] of [
      ["1", ""],
      ["", "2"],
      ["1e3", "1001"],
      ["2", "1"],
      ["0", "1"],
      ["1", "4194306"],
      ["1", "1.1"],
    ] as const)
      expect(textDocumentTarget("123", first, last)).toBeUndefined();
  });
  it("核对文档坐标与预览并保留可见标签", () => {
    const target = {
      attachmentId: row.attachmentId,
      kind: "sheet",
      section: "销售",
      cells: "B2:C3",
    } as const;
    const result = {
      reference: { ...target, revision: "C".repeat(64) },
      content: "B2 = visible",
      size: row.size,
      relativePath: row.relativePath,
      lineCount: 2,
      mimeType: "text/plain",
    };
    expect(documentKind("销售.XLSX")).toBe("sheet");
    expect(attachmentLabel("book.xlsx", target)).toBe("附件 book.xlsx · 销售 · B2:C3");
    expect(matchesTarget(row, target, result)).toBe(true);
    expect(matchesTarget(row, { ...target, cells: "B2" }, result)).toBe(false);
    expect(matchesTarget(row, { ...target, section: "一月" }, result)).toBe(false);
    expect(matchesTarget(row, { ...target, kind: "archive" }, result)).toBe(false);
  });
  it("续传只补缺片，并校验下载结果", async () => {
    const { api, ready, transfer } = fixture();
    const uploaded = await uploadFile(new File([source], "text.md"), transfer);
    expect(uploaded).toEqual(ready);
    expect(api.uploadAttachmentPart).toHaveBeenCalledExactlyOnceWith("123", "123", 1, "QQ==");
    expect(digest(await downloadFile(uploaded, transfer))).toBe(row.sha256);
    await expect(downloadFile({ ...uploaded, sha256: "0".repeat(64) }, transfer)).rejects.toThrow(
      "文件摘要",
    );
  });
  it("拒绝分片错位、错误收据和后台残留任务", async () => {
    const { controller, ready, api, transfer } = fixture();
    vi.mocked(api.downloadAttachmentPart).mockResolvedValueOnce({
      index: 1,
      content: "QQ==",
      sha256: digest(source.slice(-1)),
    });
    await expect(downloadFile(ready, transfer)).rejects.toThrow("分片");
    await expect(uploadFile(new File([source], "other.md"), transfer)).rejects.toThrow("收据");
    controller.abort();
    await expect(uploadFile(new File([source], "text.md"), transfer)).rejects.toMatchObject({
      name: "AbortError",
    });
    expect(api.uploadAttachmentPart).not.toHaveBeenCalled();
  });
  it("绑定引擎并核对模型和合计预算", () => {
    const draft: DraftAttachment = {
      key: 1,
      name: "x",
      phase: "ready",
      progress: 100,
      size: 3145728,
      destination: "codex",
      model: "second",
      preview: {
        reference: { attachmentId: "123", kind: "image", revision: "B".repeat(64) },
        content: "",
        relativePath: "x",
        lineCount: 0,
        size: 3145728,
        mimeType: "image/png",
      },
    };
    expect(checkAttachments([draft], "codex", "other", ["image"], 0)).toContain("模型已变化");
    expect(checkAttachments([draft], "agy", "second", ["image"], 0)).toContain("引擎");
    expect(checkAttachments([draft], "codex", "second", ["text"], 0)).toContain("模型");
    expect(checkAttachments([draft, draft], "codex", "second", ["image"], 0)).toContain("MiB");
    expect(checkAttachments([draft], "codex", "second", ["image"], 32001)).toContain("字符");
    expect(checkAttachments([draft], "codex", "second", ["image"], 32000)).toBe("");
  });
});
