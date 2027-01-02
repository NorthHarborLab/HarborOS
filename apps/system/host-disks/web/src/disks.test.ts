import { describe, it, expect, vi } from "vitest";
import type {
  DesktopHostDiskOperationRecord,
  DesktopHostDiskPreviewResult,
  DesktopHostLuksKeySlot,
} from "@mistyberry/desktop-sdk";
import {
  bytes,
  validMount,
  sharedParent,
  canRemove,
  labels,
  confirmed,
  pending,
  reconcile,
  uncertain,
} from "./rules";
import { initial, previewInput, payload, matchesPreview } from "./operation";
import { dictionaryPage, sendOnce, locateOperation } from "./api";
const expiresAtUtc = "2031-02-01T00:00:00Z";
const now = Date.parse(expiresAtUtc) - 1;
const plan: DesktopHostDiskPreviewResult = {
  kind: "LuksRemoveKeySlot",
  canExecute: true,
  targetDevicePath: "/dev/sda",
  targetIdentity: null,
  targetIdentityDigest: "identity",
  secondaryIdentityDigests: {},
  topologyVersion: "generation",
  safetyState: "Available",
  isDestructive: true,
  confirmationCode: "device:Ab",
  planDigest: "plan",
  expiresAtUtc,
  estimatedUsableBytes: null,
  faultToleranceSummary: null,
  blockingReasons: [],
  warnings: [],
  affectedDevices: [],
  affectedMounts: [],
};
function slot(slotIndex: number, boundToDataSegment = true): DesktopHostLuksKeySlot {
  return {
    slotIndex,
    state: "active",
    boundToDataSegment,
    kdfType: "argon2id",
    kdfMemoryKib: null,
    kdfIterationsOrTime: null,
    kdfParallel: null,
  };
}
describe("容量与路径", () => {
  it("区分无数据、零值和二进制单位", () => {
    expect([null, 0, 1023, 1024, 1.5 * 1024 ** 4].map(bytes)).toEqual([
      "—",
      "0 B",
      "1023 B",
      "1 KiB",
      "1.5 TiB",
    ]);
  });
  it("只接受受控单级路径", () => {
    expect(validMount("/mnt/mistyberry/media_1-2")).toBe(true);
    expect(validMount("/mnt/mistyberry/" + "a".repeat(48))).toBe(true);
    for (const slug of [
      "a",
      "../root",
      "Data",
      "ab/",
      "abc/def",
      "ab-",
      "-ab",
      "a".repeat(49),
      "a b",
      "ab\n",
    ])
      expect(validMount("/mnt/mistyberry/" + slug)).toBe(false);
    expect(validMount("/mnt/other/data")).toBe(false);
  });
});
describe("RAID 设备与密钥槽", () => {
  it("整盘、同盘分区、热备都不能重复占用物理父盘", () => {
    const disk = { devicePath: "/dev/sda", parentDevicePath: null },
      part = { devicePath: "/dev/sda1", parentDevicePath: disk.devicePath };
    expect(sharedParent([disk, part])).toBe(true);
    expect(sharedParent([part, { ...part, devicePath: "/dev/sda2" }])).toBe(true);
    expect(sharedParent([part, { ...disk, devicePath: "/dev/sdb" }])).toBe(false);
  });
  it("换盘时同时绑定旧盘与替换盘", () => {
    const draft = initial({ kind: "ManageRaidMember" }, "key");
    draft.raidMemberAction = "replace";
    draft.raidMemberDevice = "/dev/sdb";
    draft.raidReplacementDevice = "/dev/sdc";
    expect(previewInput(draft, []).secondaryDevicePaths).toEqual(["/dev/sdb", "/dev/sdc"]);
  });
  it("保留槽必须存活、绑定数据且不同于删除槽，包括槽号零", () => {
    const v = { usableKeySlotCount: 2, keySlots: [slot(0), slot(2), slot(3, false)] };
    expect(canRemove(v, 2, 0)).toBe(true);
    expect(canRemove(v, 0, 0)).toBe(false);
    expect(canRemove(v, 2, 3)).toBe(false);
    expect(canRemove({ ...v, usableKeySlotCount: 1 }, 0, 2)).toBe(false);
    expect(canRemove({ ...v, keySlots: [slot(0), { ...slot(2), state: "inactive" }] }, 0, 2)).toBe(
      false,
    );
  });
  it("预览不泄漏口令，提交沿用同一幂等键并绑定身份摘要", () => {
    const m = initial({ kind: "LuksRemoveKeySlot" }, "unique");
    m.targetDevicePath = plan.targetDevicePath;
    m.luksPassphrase = "dummy";
    m.luksTargetKeySlot = 0;
    m.luksVerifiedSurvivorSlot = 1;
    expect(previewInput(m, [])).toMatchObject({ targetKeySlot: 0, survivorKeySlot: 1 });
    expect(previewInput(m, [])).not.toHaveProperty("luksPassphrase");
    expect(payload(m, plan, plan.confirmationCode)).toMatchObject({
      idempotencyKey: "unique",
      expectedIdentityDigest: "identity",
      expectedTopologyVersion: "generation",
      luksTargetKeySlot: 0,
    });
  });
});
describe("防重复提交", () => {
  it("精确匹配、未到期且无阻断才可提交", () => {
    expect(confirmed(plan, plan.confirmationCode, now)).toBe(true);
    for (const c of ["device:ab", "device:Ab ", ""]) expect(confirmed(plan, c, now)).toBe(false);
    for (const p of [
      { ...plan, blockingReasons: ["占用"] },
      { ...plan, canExecute: false },
      { ...plan, expiresAtUtc: "invalid" },
    ])
      expect(confirmed(p, p.confirmationCode, now)).toBe(false);
    expect(confirmed(plan, plan.confirmationCode, now + 1)).toBe(false);
  });
  it("断线结果未知与部分写入需要继续跟踪", () => {
    expect(labels.OutcomeUnknown).toContain("请勿重复提交");
    expect(uncertain(new Error("Desktop request timed out"))).toBe(true);
    expect(uncertain({ status: 409 })).toBe(false);
    expect(pending("Executing")).toBe(true);
    expect(pending("PartiallyApplied")).toBe(true);
    expect(pending("OutcomeUnknown")).toBe(true);
    expect(pending("Succeeded")).toBe(false);
  });
  it("同一设备多条记录只认本次幂等键", () => {
    const record: DesktopHostDiskOperationRecord = {
      id: "1",
      idempotencyKey: "old",
      operationKind: "FormatFilesystem",
      status: "Succeeded",
      targetDeviceSummary: "/dev/sda",
      targetIdentityDigest: "hash",
      irreversiblePointReached: true,
      createdDeviceOrPath: null,
      errorCode: null,
      errorMessage: null,
      recoveryGuidance: null,
      actorDisplayName: "demo",
      createdAt: expiresAtUtc,
      completedAt: null,
    };
    expect(reconcile("new", [record])).toBeUndefined();
    const matched = reconcile("new", [
      record,
      { ...record, id: "2", idempotencyKey: "new", status: "Executing" },
    ]);
    expect(matched?.id).toBe("2");
    expect(matched?.status).toBe("Executing");
  });
});
it("词典保留服务端总数和所有查询条件", async () => {
  const q = { page: 3, pageSize: 20, keyword: "扇区", protocol: "ATA", category: "介质" };
  const listSmartDictionary = vi.fn(async () => ({ items: [], total: 40, page: 3, pageSize: 20 }));
  expect(await dictionaryPage({ listSmartDictionary }, q)).toEqual({
    result: [],
    page: { total: 40 },
  });
  expect(listSmartDictionary).toHaveBeenCalledWith(q);
});
it("拒绝目标变化、漏盘和额外成员，但允许展示不可执行的阻断计划", () => {
  const input = {
    kind: plan.kind,
    targetDevicePath: plan.targetDevicePath,
    secondaryDevicePaths: ["/dev/sdb"],
  };
  expect(matchesPreview(input, plan)).toBe(false);
  const complete = { ...plan, secondaryIdentityDigests: { "/dev/sdb": "hash" } };
  expect(matchesPreview(input, complete)).toBe(true);
  expect(matchesPreview(input, { ...complete, targetDevicePath: "/dev/sdc" })).toBe(false);
  expect(
    matchesPreview(input, {
      ...complete,
      secondaryIdentityDigests: { "/dev/sdb": "hash", "/dev/sdc": "extra" },
    }),
  ).toBe(false);
  expect(matchesPreview(input, { ...plan, canExecute: false })).toBe(true);
});
it("写请求超时只发送一次，后续只查询记录，明确冲突返回调用方", async () => {
  const send = vi.fn(async () => {
    throw new Error("Desktop request timed out");
  });
  const listOperations = vi.fn(async () => []);
  expect(await sendOnce(send)).toBeNull();
  for (let i = 0; i < 2; i++)
    expect(await locateOperation({ listOperations }, "key", [])).toBeUndefined();
  expect(send).toHaveBeenCalledTimes(1);
  expect(listOperations).toHaveBeenCalledTimes(2);
  await expect(
    sendOnce(async () => {
      throw Object.assign(new Error("conflict"), { status: 409 });
    }),
  ).rejects.toThrow("conflict");
});

describe("SDK 1.2.0 布局与宿主反馈合规自检", () => {
  it("全目录零页内 FeedbackToast / .banner、零重复 <h1>、零硬编码颜色与零裸调不兼容浏览器 API", async () => {
    const fs = await import("node:fs");
    const path = await import("node:path");
    const srcRoot = path.resolve(import.meta.dirname);
    const files: string[] = [];
    const walk = (dir: string) => {
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) walk(full);
        else if (/\.(vue|ts|css)$/.test(entry.name) && !entry.name.endsWith(".test.ts")) {
          files.push(full);
        }
      }
    };
    walk(srcRoot);
    expect(files.length).toBeGreaterThan(0);

    const workspaceSource = fs.readFileSync(
      path.join(srcRoot, "components/DiskWorkspace.vue"),
      "utf8",
    );
    expect(workspaceSource).toContain("AppSidebarLayout");

    for (const filePath of files) {
      const content = fs.readFileSync(filePath, "utf8");
      expect(content, filePath).not.toMatch(/FeedbackToast|useToastFeedback/);
      expect(content, filePath).not.toMatch(/window\.(alert|confirm)\b/);
      expect(content, filePath).not.toMatch(/crypto\.randomUUID|navigator\.clipboard/);
      if (filePath.endsWith(".vue") || filePath.endsWith(".css")) {
        expect(content, filePath).not.toMatch(/<h1[\s>]/i);
        expect(content, filePath).not.toMatch(/class="[^"]*\b(banner|notices)\b/);
        expect(content, filePath).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
      }
    }
  });
});
