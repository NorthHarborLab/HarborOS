import { describe, expect, it, vi } from "vitest";
import type {
  DesktopDevAttachment,
  DesktopDevAttachmentIndex,
  DesktopDevAttachmentTarget,
} from "@mistyberry/desktop-sdk";
import { newAttachment, prepareAttachment } from "./attachmentDraft";
import {
  attachmentReferences,
  attachmentSize,
  checkAttachments,
  digest,
  type AttachmentApi,
} from "./attachments";

function fixture(name = "note.txt") {
  const data = new TextEncoder().encode("line one\nline two");
  const row: DesktopDevAttachment = {
    relativePath: name,
    attachmentId: "id",
    partSize: 262144,
    size: data.length,
    uploaded: [0],
    ready: true,
    sha256: digest(data),
    expiresAt: "2099-01-01T00:00:00Z",
  };
  const api: AttachmentApi = {
    beginAttachment: vi.fn(async () => ({ ...row, ready: false, uploaded: [] })),
    uploadAttachmentPart: vi.fn(async () => ({ ...row, ready: false })),
    completeAttachment: vi.fn(async () => row),
    inspectAttachment: vi.fn(),
    previewAttachment: vi.fn(async (_ws: string, target: DesktopDevAttachmentTarget) => ({
      reference: { ...target, revision: "stamp" },
      relativePath: name,
      size: row.size,
      mimeType: "text/plain",
      content: "line one\nline two",
      lineCount: 2,
    })),
    cancelAttachment: vi.fn(),
    downloadAttachmentPart: vi.fn(),
    listAttachments: vi.fn(),
  };
  const item = newAttachment(new File([data], name), "codex", "model");
  const controller = new AbortController();
  const prepare = (target?: DesktopDevAttachmentTarget) =>
    prepareAttachment(item, api, "work", controller.signal, target);
  const issue = () => checkAttachments([item], "codex", "model", ["text"], 0);
  return { api, item, prepare, issue, controller, row };
}

describe("输入区自动附件", () => {
  it("选取后上传并核对引用，提交只包含收据", async () => {
    const { api, item, prepare, issue } = fixture();
    const result = prepare();
    expect(issue()).toBeTruthy();
    expect(() => attachmentReferences([item])).toThrow("attachment_not_ready");
    await result;
    expect(api.completeAttachment).toHaveBeenCalledExactlyOnceWith("work", "id");
    expect(api.previewAttachment).toHaveBeenCalledExactlyOnceWith("work", {
      attachmentId: "id",
      kind: "text",
    });
    expect(attachmentSize([item])).toBe(17);
    expect(issue()).toBe("");
    expect(item.file).toBeUndefined();
    expect(attachmentReferences([item])).toEqual([
      { kind: "text", attachmentId: "id", revision: "stamp" },
    ]);
    expect(checkAttachments([item, item], "codex", "model", ["text"], 0)).toContain("重复");
  });
  it("分片失败保留原件，重试自动完成", async () => {
    const { api, item, prepare, issue } = fixture();
    vi.mocked(api.uploadAttachmentPart).mockRejectedValueOnce(new Error("offline"));
    await prepare();
    expect(item.phase).toBe("failed");
    expect(item.file?.name).toBe("note.txt");
    expect(issue()).toBeTruthy();
    expect(api.previewAttachment).not.toHaveBeenCalled();
    await prepare();
    expect(api.beginAttachment).toHaveBeenCalledTimes(2);
    expect(issue()).toBe("");
  });
  it("取消后忽略已返回的校验结果", async () => {
    const { api, item, prepare, controller } = fixture();
    const ready = vi.mocked(api.previewAttachment).getMockImplementation()!;
    vi.mocked(api.previewAttachment).mockImplementation(async (...args) => {
      const result = await ready(...args);
      controller.abort();
      return result;
    });
    await prepare();
    expect(item.preview).toBeUndefined();
    expect(item.phase).not.toBe("ready");
  });
  it("不接受服务端返回其他选区，重试只重新读取选区", async () => {
    const { api, item, prepare, issue } = fixture();
    const ready = vi.mocked(api.previewAttachment).getMockImplementation()!;
    vi.mocked(api.previewAttachment).mockImplementationOnce((ws, target) =>
      ready(ws, { ...target, startLine: 2, endLine: 2 }),
    );
    await prepare();
    expect(item.phase).toBe("failed");
    expect(issue()).toBeTruthy();
    await prepare();
    expect(api.beginAttachment).toHaveBeenCalledTimes(1);
    expect(issue()).toBe("");
  });
  it.each<[string, DesktopDevAttachmentIndex, Partial<DesktopDevAttachmentTarget>]>([
    [
      "report.PDF",
      { kind: "pdf", sections: [], count: 10 },
      { kind: "pdf", startLine: 1, endLine: 10 },
    ],
    ["report.docx", { kind: "word", sections: [], count: 23 }, { kind: "word" }],
    [
      "report.zip",
      { kind: "archive", sections: ["data.txt"], count: 1 },
      { kind: "archive", section: "data.txt" },
    ],
  ])("完整内容可用时自动准备 %s", async (file, index, target) => {
    const { api, item, prepare } = fixture(file);
    vi.mocked(api.inspectAttachment).mockResolvedValue(index);
    await prepare();
    expect(item.phase).toBe("ready");
    expect(api.previewAttachment).toHaveBeenCalledWith("work", { ...target, attachmentId: "id" });
  });
  it.each<[string, DesktopDevAttachmentIndex, DesktopDevAttachmentTarget]>([
    [
      "report.pdf",
      { kind: "pdf", sections: [], count: 11 },
      { attachmentId: "id", kind: "pdf", startLine: 2, endLine: 5 },
    ],
    [
      "report.xlsx",
      { kind: "sheet", sections: ["sheet1"], count: 1 },
      { attachmentId: "id", kind: "sheet", section: "sheet1", cells: "A1:B2" },
    ],
    [
      "report.zip",
      { kind: "archive", sections: ["a", "b"], count: 2 },
      { attachmentId: "id", kind: "archive", section: "b" },
    ],
  ])("需要选择范围时保留 %s，不截断或默认选第一项", async (file, index, target) => {
    const { api, item, prepare, issue } = fixture(file);
    vi.mocked(api.inspectAttachment).mockResolvedValue(index);
    await prepare();
    expect(item.phase).toBe("select");
    expect(issue()).not.toBe("");
    expect(api.previewAttachment).not.toHaveBeenCalled();
    await prepare(target);
    expect(api.beginAttachment).toHaveBeenCalledTimes(1);
    expect(attachmentReferences([item])).toEqual([{ ...target, revision: "stamp" }]);
  });
  it("全文超限后行内指定行号，无需重传", async () => {
    const { api, item, prepare, issue } = fixture();
    vi.mocked(api.previewAttachment).mockRejectedValueOnce(
      Object.assign(new Error("invalid_request"), { status: 400 }),
    );
    await prepare();
    expect(item.phase).toBe("select");
    await prepare({ kind: "text", attachmentId: "id", startLine: 1, endLine: 1 });
    expect(item.phase).toBe("ready");
    expect(issue()).toBe("");
    expect(api.uploadAttachmentPart).toHaveBeenCalledTimes(1);
  });
  it("阻止过期附件发送", async () => {
    const { row, prepare, issue } = fixture();
    row.expiresAt = "2020-01-01T00:00:00Z";
    await prepare();
    expect(issue()).toContain("过期");
  });
});
