import type {
  DesktopHostBackup,
  DesktopHostBackupItem,
  DesktopHostBackupList,
} from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ref } from "vue";
import { downloadBackup, loadBackups } from "./api";
import { formatBytes } from "./definitions/columns";
import { initialDraft, initialPlanDraft, prepareBackup, preparePlan } from "./definitions/fields";

describe("创建 MistyBerry Backup 备份包", () => {
  it("默认备份全部数据库，不加密并存放在本地仓库", () => {
    expect(prepareBackup(initialDraft, 2).input).toEqual({
      name: null,
      includeDatabases: true,
      selectedDatabases: [],
      extraPaths: [],
      excludePatterns: [],
      symlinkPolicy: "skip",
      destinationKind: "local",
      targetPath: null,
      targetDeviceId: null,
      ossBucketKey: null,
      sftpRemoteHostId: null,
      encryptionMode: "none",
      password: null,
      retentionKeepLatest: null,
    });
  });

  it("保留路径内部空格，按行去重，支持自定义排除规则与目标配置", () => {
    expect(
      prepareBackup(
        {
          ...initialDraft,
          name: "  发版前 ",
          paths: " /srv/app data \r\n\n/srv/config\n/srv/app data",
          excludes: "*.log\nnode_modules\n*.log",
          destinationKind: "oss",
          ossBucketKey: "nightly-backups",
          encryptionMode: "password",
          password: "strong-password-123",
          keep: 1,
          includeDatabases: false,
        },
        0,
      ).input,
    ).toEqual({
      name: "发版前",
      extraPaths: ["/srv/app data", "/srv/config"],
      excludePatterns: ["*.log", "node_modules"],
      includeDatabases: false,
      selectedDatabases: null,
      symlinkPolicy: "skip",
      destinationKind: "oss",
      targetPath: null,
      targetDeviceId: null,
      ossBucketKey: "nightly-backups",
      sftpRemoteHostId: null,
      encryptionMode: "password",
      password: "strong-password-123",
      retentionKeepLatest: 1,
    });
  });

  it.each([0, -1, 1.5, 2147483648])("拒绝无效保留份数 %s", (keep) => {
    expect(prepareBackup({ ...initialDraft, keep }, 1).error).toContain("保留份数");
  });

  it("拒绝空备份、相对路径、过短密码与缺失目标", () => {
    expect(prepareBackup(initialDraft, 0).input).toBeUndefined();
    expect(
      prepareBackup({ ...initialDraft, includeDatabases: false, paths: " \n" }, 1).input,
    ).toBeUndefined();
    expect(prepareBackup({ ...initialDraft, paths: "srv" }, 3).error).toContain("绝对路径");
    expect(
      prepareBackup({ ...initialDraft, encryptionMode: "password", password: "short" }, 1).error,
    ).toContain("8");
    expect(prepareBackup({ ...initialDraft, destinationKind: "special-path" }, 1).error).toContain(
      "设备",
    );
    expect(prepareBackup({ ...initialDraft, destinationKind: "oss" }, 1).error).toContain("逻辑桶");
    expect(prepareBackup({ ...initialDraft, destinationKind: "sftp" }, 1).error).toContain(
      "远程主机",
    );
  });

  it("按契约限制名称和附加路径数量", () => {
    const draft = {
      ...initialDraft,
      name: "a".repeat(128),
      paths: Array.from({ length: 128 }, (_, i) => "/srv/" + i).join("\n"),
    };
    expect(prepareBackup(draft, 1).input?.extraPaths).toHaveLength(128);
    expect(prepareBackup({ ...draft, paths: draft.paths + "\n/extra" }, 1).input).toBeUndefined();
    expect(prepareBackup({ ...draft, name: draft.name + "x" }, 1).input).toBeUndefined();
  });

  it("校验自动与条件备份方案输入", () => {
    expect(preparePlan({ ...initialPlanDraft, name: "每晚备份" }).input?.name).toBe("每晚备份");
    expect(preparePlan({ ...initialPlanDraft, name: "" }).error).toContain("名称");
    expect(
      preparePlan({
        ...initialPlanDraft,
        name: "口令方案",
        encryptionMode: "password",
        passwordSecretReference: "",
      }).error,
    ).toContain("密钥引用");
    expect(
      preparePlan({
        ...initialPlanDraft,
        name: "U盘方案",
        deviceTriggerEnabled: true,
        triggerDeviceId: "",
      }).error,
    ).toContain("设备");
    expect(
      preparePlan({
        ...initialPlanDraft,
        name: "变更方案",
        pathChangeTriggerEnabled: true,
        paths: "",
      }).error,
    ).toContain("源路径");
  });

  it("响应式草稿经 preparePlan 和 prepareBackup 输出后可被 structuredClone 克隆", () => {
    const planDraft = ref({
      ...initialPlanDraft,
      name: "每日备份",
      selectedDatabases: ["host.db", "tasks.db"],
    });
    const preparedPlan = preparePlan(planDraft.value);
    expect(preparedPlan.input).toBeDefined();
    expect(structuredClone(preparedPlan.input)).toEqual(preparedPlan.input);
    expect(preparedPlan.input!.selectedDatabases).not.toBe(planDraft.value.selectedDatabases);

    const backupDraft = ref({
      ...initialDraft,
      selectedDatabases: ["host.db"],
    });
    const preparedBackup = prepareBackup(backupDraft.value, 1);
    expect(preparedBackup.input).toBeDefined();
    expect(structuredClone(preparedBackup.input)).toEqual(preparedBackup.input);
    expect(preparedBackup.input!.selectedDatabases).not.toBe(backupDraft.value.selectedDatabases);
  });
});

const item: DesktopHostBackupItem = {
  id: "backup-01",
  name: "升级前",
  fileName: "backup-01.tar.gz",
  sha256: "a".repeat(64),
  includedDatabases: ["host.db"],
  includedPaths: [],
  sizeBytes: 1536,
  entryCount: 1,
  createdAt: "2026-12-20T10:00:00Z",
  createdBy: "admin",
  verified: true,
  encryptionMode: "none",
  destinationKind: "local",
  destinationTarget: "local:/srv/backups",
  triggerKind: "manual",
};

function fixture(canManage: boolean): DesktopHostBackup {
  const list: DesktopHostBackupList = {
    canManage,
    backupRootPath: "/srv/backups",
    detectedSqliteDatabases: ["host.db", "tasks.db"],
    totalSizeBytes: 1536,
    items: [item],
    total: 1,
  };
  return {
    list: async () => list,
    listTargets: vi.fn(),
    browseFs: vi.fn(),
    create: vi.fn(),
    delete: vi.fn(),
    verify: vi.fn(),
    createDownloadTicket: vi.fn(async () => ({
      ticket: "sample",
      downloadUrl: "https://desktop.example/api/host/backups/download/sample",
      fileName: item.fileName,
      sizeBytes: item.sizeBytes,
      expiresAt: "2026-12-20T10:15:00Z",
    })),
    listPlans: vi.fn(async () => []),
    createPlan: vi.fn(),
    updatePlan: vi.fn(),
    deletePlan: vi.fn(),
    runPlan: vi.fn(),
  };
}

describe("快照列表与下载", () => {
  afterEach(() => vi.unstubAllGlobals());
  it.each([
    [false, false, false],
    [false, true, false],
    [true, false, false],
    [true, true, true],
  ])("桌面授权 %s、服务端授权 %s 时管理操作可见性为 %s", async (desktop, server, allowed) => {
    const can = vi.fn(async () => desktop);
    const { summary, page } = await loadBackups(fixture(server), { can });
    expect(can).toHaveBeenCalledWith("host.backup", "manage");
    expect(summary.canManage).toBe(allowed);
    expect(summary.detectedSqliteDatabases).toHaveLength(2);
    expect(summary).not.toHaveProperty("items");
    expect(page).toEqual({ page: { total: 1 }, result: [item] });
    expect(formatBytes(summary.totalSizeBytes)).toBe("1.5 KiB");
    expect(formatBytes(0)).toBe("0 B");
  });

  it("使用列表中的备份包 ID 获取票据并支持流式解密参数", async () => {
    const api = fixture(false);
    const { page } = await loadBackups(api, { can: async () => false });
    const link = { click: vi.fn() };
    vi.stubGlobal("document", { createElement: () => link });
    await downloadBackup(api, page.result[0]!.id, { decrypt: true, password: "secret" });
    expect(api.createDownloadTicket).toHaveBeenCalledWith("backup-01", {
      decrypt: true,
      password: "secret",
    });
    expect(link).toMatchObject({
      href: "https://desktop.example/api/host/backups/download/sample",
      download: item.fileName,
    });
    expect(link.click).toHaveBeenCalledOnce();
  });

  it("票据签发失败时不触发下载并保留错误", async () => {
    const api = fixture(false);
    const createElement = vi.fn();
    vi.stubGlobal("document", { createElement });
    vi.mocked(api.createDownloadTicket).mockRejectedValue(new Error("未找到指定备份包"));
    await expect(downloadBackup(api, item.id)).rejects.toThrow("未找到指定备份包");
    expect(createElement).not.toHaveBeenCalled();
  });
});
