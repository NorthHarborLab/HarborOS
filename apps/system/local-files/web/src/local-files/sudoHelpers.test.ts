import type { DesktopSudoStatus } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import {
  buildSafeSvgDataUri,
  computeSudoRemainingSeconds,
  countTextLines,
  detectLineEnding,
  formatCountdownMmSs,
  isLocalFileConflictError,
  isPreviewSudoRetryableError,
  isSudoElevationRequiredError,
  isUserCancelledError,
  runWithLocalSudoRetry,
} from "./sudoHelpers";

function createSudoStatus(overrides: Partial<DesktopSudoStatus> = {}): DesktopSudoStatus {
  return {
    allowSudo: true,
    isSuperAdmin: true,
    elevated: true,
    elevatedUntil: "2026-12-19T06:15:00Z",
    remainingSeconds: 900,
    requireMfa: false,
    hostAgentConnected: true,
    ...overrides,
  };
}

describe("local-files Sudo session & preview helpers", () => {
  it("computes remaining Sudo seconds and mm:ss countdown labels", () => {
    const now = Date.parse("2026-12-19T06:05:02Z");
    const status = createSudoStatus({ elevatedUntil: "2026-12-19T06:15:00Z" });
    expect(computeSudoRemainingSeconds(status, now)).toBe(598);
    expect(formatCountdownMmSs(598)).toBe("09:58");
    expect(computeSudoRemainingSeconds(createSudoStatus({ elevated: false }), now)).toBe(0);
  });

  it("detects CRLF vs LF line endings, line counts, and encodes safe SVG data URIs", () => {
    expect(detectLineEnding("a\nb\n")).toBe("LF");
    expect(detectLineEnding("a\r\nb\r\n")).toBe("CRLF");
    expect(countTextLines("")).toBe(1);
    expect(countTextLines("one\ntwo\nthree")).toBe(3);

    const uri = buildSafeSvgDataUri('<svg xmlns="http://www.w3.org/2000/svg"><rect/></svg>');
    expect(uri.startsWith("data:image/svg+xml;charset=utf-8,")).toBe(true);
    expect(uri).not.toContain("<svg");
  });

  it("recognizes 403 sudo_elevation_required, 409 local-file-conflict, and USER_CANCELLED", () => {
    expect(
      isSudoElevationRequiredError(
        Object.assign(new Error("需要 Sudo 提权"), {
          code: "sudo_elevation_required",
          status: 403,
        }),
      ),
    ).toBe(true);

    expect(
      isLocalFileConflictError(
        Object.assign(new Error("文件已变更"), {
          code: "local-file-conflict",
          status: 409,
        }),
      ),
    ).toBe(true);

    expect(
      isLocalFileConflictError(
        Object.assign(new Error("操作正在提交"), {
          code: "BUSY",
          status: 409,
        }),
      ),
    ).toBe(false);

    expect(
      isUserCancelledError(
        Object.assign(new Error("取消"), {
          code: "USER_CANCELLED",
          status: 400,
        }),
      ),
    ).toBe(true);

    expect(
      isPreviewSudoRetryableError(
        Object.assign(new Error("OS 权限拒绝"), {
          code: "local-file-os-denied",
          status: 403,
        }),
        true,
        false,
      ),
    ).toBe(true);

    expect(
      isPreviewSudoRetryableError(
        Object.assign(new Error("超出主目录边界"), {
          code: "local-file-outside-home",
          status: 403,
        }),
        true,
        false,
      ),
    ).toBe(true);

    // Must not loop if already using sudo or user is not allowed Sudo
    expect(
      isPreviewSudoRetryableError(
        Object.assign(new Error("OS 权限拒绝"), {
          code: "local-file-os-denied",
          status: 403,
        }),
        false,
        false,
      ),
    ).toBe(false);
    expect(
      isPreviewSudoRetryableError(
        Object.assign(new Error("OS 权限拒绝"), {
          code: "local-file-os-denied",
          status: 403,
        }),
        true,
        true,
      ),
    ).toBe(false);
  });

  it("prompts requestElevation and retries with sudo=true when backend throws sudo_elevation_required", async () => {
    const elevated = createSudoStatus();
    const requestElevation = vi.fn<() => Promise<DesktopSudoStatus>>().mockResolvedValue(elevated);
    const onElevated = vi.fn();
    const run = vi
      .fn<(sudo: boolean) => Promise<string>>()
      .mockRejectedValueOnce(
        Object.assign(new Error("需要 Sudo"), { code: "sudo_elevation_required", status: 403 }),
      )
      .mockResolvedValueOnce("ok-after-sudo");

    const result = await runWithLocalSudoRetry({
      sudoMode: false,
      requestElevation,
      onElevated,
      reason: "读取受保护目录 /etc",
      run,
    });

    expect(result).toBe("ok-after-sudo");
    expect(requestElevation).toHaveBeenCalledWith("读取受保护目录 /etc");
    expect(onElevated).toHaveBeenCalledWith(elevated);
    expect(run).toHaveBeenNthCalledWith(1, false);
    expect(run).toHaveBeenNthCalledWith(2, true);
  });
});
