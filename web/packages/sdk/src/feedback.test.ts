import { describe, expect, it, vi } from "vitest";
import { createFeedbackClient } from "./feedbackClient";
import { dispatchFeedback, parseMessageOptions, parseTipOptions } from "./feedback";

describe("desktop feedback contract", () => {
  it("validates message buttons and normalizes safe text", () => {
    expect(
      parseMessageOptions({
        type: "question",
        title: " 删除记录 ",
        content: " 确认继续吗？ ",
        buttons: [
          { id: "cancel", label: "取消", variant: "secondary", autofocus: true },
          { id: "delete", label: "删除", variant: "danger" },
        ],
      }),
    ).toEqual({
      type: "question",
      title: "删除记录",
      content: "确认继续吗？",
      buttons: [
        { id: "cancel", label: "取消", variant: "secondary", autofocus: true },
        { id: "delete", label: "删除", variant: "danger" },
      ],
    });
    expect(() =>
      parseMessageOptions({
        content: "重复按钮",
        buttons: [
          { id: "same", label: "一" },
          { id: "same", label: "二" },
        ],
      }),
    ).toThrow("unique");
  });

  it("limits right-top tip duration and disallows question tips", () => {
    expect(parseTipOptions({ content: "已保存", durationMs: 4_000 })).toEqual({
      type: "info",
      content: "已保存",
      durationMs: 4_000,
      icon: true,
    });
    expect(() => parseTipOptions({ type: "question", content: "继续吗" })).toThrow("invalid");
    expect(() => parseTipOptions({ content: "过短", durationMs: 100 })).toThrow("between");
  });

  it("dispatches only through the explicit host capability", async () => {
    const feedback = { message: vi.fn().mockResolvedValue({ buttonId: "ok" }), tip: vi.fn() };
    await expect(
      dispatchFeedback("feedback.message", { content: "完成" }, feedback),
    ).resolves.toEqual({ buttonId: "ok" });
    expect(feedback.message).toHaveBeenCalledWith({ type: "info", content: "完成" });
    await expect(
      dispatchFeedback("feedback.tip", { content: "完成" }, undefined),
    ).rejects.toMatchObject({
      code: "NOT_SUPPORTED",
    });
  });
});

describe("desktop feedback client", () => {
  it("keeps callbacks inside the module and invokes only the selected action", async () => {
    const selected = vi.fn();
    const skipped = vi.fn();
    const call = vi.fn().mockResolvedValue({ buttonId: "archive" });
    const client = createFeedbackClient(call);
    await client.message.confirm({
      type: "question",
      content: "如何处理？",
      buttons: [
        { id: "cancel", label: "取消", callback: skipped },
        { id: "archive", label: "归档", callback: selected },
      ],
    });
    expect(call).toHaveBeenCalledWith("feedback.message", {
      type: "question",
      content: "如何处理？",
      buttons: [
        { id: "cancel", label: "取消" },
        { id: "archive", label: "归档" },
      ],
    });
    expect(selected).toHaveBeenCalledOnce();
    expect(skipped).not.toHaveBeenCalled();
  });

  it("offers question and typed tip shortcuts", async () => {
    const call = vi
      .fn()
      .mockResolvedValueOnce({ buttonId: "confirm" })
      .mockResolvedValueOnce(undefined);
    const client = createFeedbackClient(call);
    await expect(client.message.question("继续吗？")).resolves.toBe(true);
    await client.tip.warning({ content: "连接较慢", durationMs: 6_000 });
    expect(call).toHaveBeenNthCalledWith(1, "feedback.message", {
      type: "question",
      content: "继续吗？",
    });
    expect(call).toHaveBeenNthCalledWith(2, "feedback.tip", {
      type: "warning",
      content: "连接较慢",
      durationMs: 6_000,
    });
  });
});
