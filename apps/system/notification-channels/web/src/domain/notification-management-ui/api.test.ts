import { setDesktopLocale, useAppFeedback } from "@mistyberry/desktop-sdk";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { errorMessage, gridPage, notifyAdminError } from "./api";
import { channelColumns, policyColumns } from "./definitions/columns";
import { targetSummary } from "./policies/targets";
import { stateText } from "./shared/presentation";

function createMockFeedback() {
  const tip = {
    show: vi.fn().mockResolvedValue(undefined),
    info: vi.fn().mockResolvedValue(undefined),
    success: vi.fn().mockResolvedValue(undefined),
    warning: vi.fn().mockResolvedValue(undefined),
    error: vi.fn().mockResolvedValue(undefined),
    failed: vi.fn().mockResolvedValue(undefined),
  };
  const message = {
    show: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
    error: vi.fn(),
    failed: vi.fn(),
    question: vi.fn(),
    confirm: vi.fn(),
  };
  return { tip, message, feedback: useAppFeedback({ tip, message }) };
}

describe("notification-channels host feedback and bilingual i18n", () => {
  beforeEach(() => {
    setDesktopLocale("zh-CN");
  });

  it("delegates gridPage failures and 409 conflicts to host client.tip.error via useAppFeedback", async () => {
    const { tip, feedback } = createMockFeedback();

    const conflict = Object.assign(new Error("版本冲突"), { status: 409 });
    const empty = await gridPage(async () => {
      throw conflict;
    }, feedback);

    expect(empty).toEqual({ result: [], page: { total: 0 } });
    expect(tip.error).toHaveBeenCalledWith("版本冲突。请关闭弹窗，刷新后重试");

    await notifyAdminError(feedback, new Error("密钥不可用"));
    expect(tip.error).toHaveBeenCalledWith("密钥不可用");
  });

  it("translates error messages, columns, state badges, and target summaries in en-US", async () => {
    const { tip, feedback } = createMockFeedback();
    setDesktopLocale("en-US");

    const conflict = Object.assign(new Error("Version conflict"), { status: 409 });
    expect(errorMessage(conflict)).toBe(
      "Version conflict. Please close the dialog, refresh, and try again.",
    );

    await notifyAdminError(feedback, {});
    expect(tip.error).toHaveBeenCalledWith("Operation failed. Please try again.");

    expect(stateText(true)).toBe("Enabled");
    expect(stateText(false)).toBe("Disabled");
    expect(stateText(undefined)).toBe("Unavailable");

    const cols = channelColumns(new Set(["name", "isEnabled", "hasSecret"]), true);
    expect(cols.map((c) => c.title)).toEqual([
      "Channel Name",
      "Status",
      "Secret Binding",
      "Actions",
    ]);

    const pCols = policyColumns(true);
    expect(pCols.map((c) => c.title)).toEqual([
      "Severity Level",
      "Level Key",
      "Status",
      "Target Users",
      "Updated At",
      "Actions",
    ]);

    expect(
      targetSummary(
        ["1", "2"],
        new Map([
          ["1", "Alice"],
          ["2", "Bob"],
        ]),
      ),
    ).toBe("2 assigned · Alice, Bob");
  });
});
