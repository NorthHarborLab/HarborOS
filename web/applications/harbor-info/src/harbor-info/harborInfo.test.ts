import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type * as Vue from "vue";
import { effectScope, nextTick, onBeforeUnmount, onMounted, type EffectScope } from "vue";
import {
  FOUNDATION_MODULES,
  aggregateSystemStatus,
  serviceMeta,
} from "./definitions/foundationModules";
import { securityFields, securityBooleanFields } from "./definitions/constants";
import type { SecuritySettings, SecurityValues } from "./definitions/types";
import { changedSecurityFields, validateSecurity } from "./definitions/validation";
import { useHarborInfo } from "./useHarborInfo";

const mocks = vi.hoisted(() => ({
  ready: vi.fn(),
  status: vi.fn(),
  can: vi.fn(),
  refresh: vi.fn(),
  subscribe: vi.fn(),
  opened: vi.fn(),
  unsubscribe: vi.fn(),
  security: vi.fn(),
  securityEditAccess: vi.fn(),
  updateSecurity: vi.fn(),
  setDirty: vi.fn(async () => {}),
  destroy: vi.fn(),
}));
vi.mock("vue", async (original) => ({
  ...(await original<typeof Vue>()),
  onMounted: vi.fn(),
  onBeforeUnmount: vi.fn(),
}));
vi.mock("@harbor/desktop-sdk", () => ({
  formatDesktopDateTime: () => "2026-12-24 12:00",
  createDesktopClient: () => ({
    ready: mocks.ready,
    onWindowOpened: mocks.opened,
    permissions: { can: mocks.can, refresh: mocks.refresh, subscribe: mocks.subscribe },
    systemStatus: { get: mocks.status },
    identityAdministration: {
      security: mocks.security,
      securityEditAccess: mocks.securityEditAccess,
      updateSecurity: mocks.updateSecurity,
    },
    window: { setDirty: mocks.setDirty },
    destroy: mocks.destroy,
  }),
}));
vi.mock("@harbor/desktop-sdk/ui/theme", () => ({
  bindModuleTheme: () => ({ initialize: vi.fn(), stop: vi.fn() }),
}));
describe("Harbor Info foundation modules aggregation", () => {
  it("registers all 10 embedded foundation modules in canonical order", () => {
    expect(FOUNDATION_MODULES.map((item) => item.appId)).toEqual([
      "harbor-identity",
      "harbor-secrets",
      "harbor-packages",
      "harbor-audit",
      "harbor-notification",
      "harbor-ai",
      "harbor-storage",
      "harbor-tasks",
      "harbor-host",
      "harbor-dev-agent",
    ]);
  });

  it("aggregates all 10 healthy foundation modules", () => {
    const result = aggregateSystemStatus({
      project: "Harbor",
      ready: true,
      services: FOUNDATION_MODULES.map((item) => ({ appId: item.appId, ready: true })),
    });
    expect(result.ready).toBe(true);
    expect(result.foundationTotal).toBe(10);
    expect(result.foundationReadyCount).toBe(10);
    expect(result.degradedCount).toBe(0);
    expect(result.modules).toHaveLength(10);
    expect(result.modules.every((item) => item.ready && item.reported)).toBe(true);
  });

  it("marks unreported or unready foundation modules as degraded", () => {
    const result = aggregateSystemStatus({
      project: "Harbor",
      ready: false,
      services: [
        { appId: "harbor-identity", ready: true },
        { appId: "harbor-secrets", ready: true },
        { appId: "harbor-packages", ready: true },
        { appId: "harbor-host", ready: false },
      ],
    });
    expect(result.ready).toBe(false);
    expect(result.foundationTotal).toBe(10);
    expect(result.foundationReadyCount).toBe(3);
    expect(result.degradedCount).toBe(7);
    const secrets = result.modules.find((item) => item.appId === "harbor-secrets");
    expect(secrets).toMatchObject({ ready: true, reported: true, name: "密钥库" });
    const packages = result.modules.find((item) => item.appId === "harbor-packages");
    expect(packages).toMatchObject({ ready: true, reported: true, name: "桌面应用包" });
    const devAgent = result.modules.find((item) => item.appId === "harbor-dev-agent");
    expect(devAgent).toMatchObject({ ready: false, reported: false, name: "研发工作台" });
    const host = result.modules.find((item) => item.appId === "harbor-host");
    expect(host).toMatchObject({ ready: false, reported: true, name: "宿主机服务" });
    expect(serviceMeta("harbor-host").recoveryHint).toContain("单体宿主");
  });
});
const values: SecurityValues = {
  allowRootLogin: false,
  sudoElevationTtlMinutes: 15,
  requireMfaForSudo: false,
  loginFailureLimit: 5,
  loginFailureWindowMinutes: 15,
  loginLockMinutes: 15,
  passwordMaxLength: 128,
  passwordMinLength: 15,
  sessionDurationHours: 24,
  sourceFailureLimit: 50,
  trustedDeviceDays: 7,
  webPasswordlessEnabled: false,
  cibaLoginEnabled: true,
  passkeyLoginEnabled: true,
  passwordLoginEnabled: true,
  requirePasswordlessForAdmins: false,
  cibaChallengeTtlSeconds: 120,
  stepUpApprovalEnabled: true,
};
const initial: SecuritySettings = {
  ...values,
  editableFields: [...securityFields, ...securityBooleanFields].map((field) => field.key),
};

describe("security validation", () => {
  it("retains a working sign-in method and validates CIBA and boolean values", () => {
    const policy = { ...values, passwordLoginEnabled: false };
    expect(() => validateSecurity(policy)).toThrow("关闭密码登录前");
    expect(() =>
      validateSecurity({
        ...policy,
        webPasswordlessEnabled: true,
        cibaLoginEnabled: false,
        passkeyLoginEnabled: false,
      }),
    ).toThrow("无密码方式");
    expect(() => validateSecurity({ ...policy, webPasswordlessEnabled: true })).not.toThrow();
    for (const cibaChallengeTtlSeconds of [29, 601, 40.1, NaN])
      expect(() => validateSecurity({ ...values, cibaChallengeTtlSeconds })).toThrow("CIBA");
    const invalid = { ...values };
    Reflect.deleteProperty(invalid, "stepUpApprovalEnabled");
    expect(() => validateSecurity(invalid)).toThrow("开关状态无效");
  });
  it("submits only changed fields granted by preflight", () => {
    const draft = { ...values, loginFailureLimit: 8, trustedDeviceDays: 30 };
    expect(changedSecurityFields(values, draft, ["loginFailureLimit"])).toEqual({
      loginFailureLimit: 8,
    });
  });

  it("enforces field ranges and the password length relationship", () => {
    expect(() => validateSecurity({ ...values, passwordMinLength: 129 })).toThrow();
    expect(() =>
      validateSecurity({ ...values, passwordMinLength: 64, passwordMaxLength: 32 }),
    ).toThrow("最小长度不能大于最大长度");
  });

  it("validates Linux root guard and Sudo elevation policy fields with field permissions", () => {
    expect(() => validateSecurity({ ...values, sudoElevationTtlMinutes: 0 })).toThrow(
      "Sudo 提权有效期",
    );
    expect(() => validateSecurity({ ...values, sudoElevationTtlMinutes: 121 })).toThrow(
      "Sudo 提权有效期",
    );

    const draft: SecurityValues = {
      ...values,
      allowRootLogin: true,
      sudoElevationTtlMinutes: 30,
      requireMfaForSudo: true,
    };
    expect(
      changedSecurityFields(values, draft, ["sudoElevationTtlMinutes", "requireMfaForSudo"]),
    ).toEqual({
      sudoElevationTtlMinutes: 30,
      requireMfaForSudo: true,
    });
    expect(
      changedSecurityFields(values, draft, [
        "allowRootLogin",
        "sudoElevationTtlMinutes",
        "requireMfaForSudo",
      ]),
    ).toEqual({
      allowRootLogin: true,
      sudoElevationTtlMinutes: 30,
      requireMfaForSudo: true,
    });
  });
});
describe("useHarborInfo", () => {
  let scope: EffectScope;
  const denied = Object.assign(new Error("权限已收回"), { status: 403 });
  beforeEach(() => {
    vi.clearAllMocks();
    scope = effectScope();
    mocks.ready.mockResolvedValue({});
    mocks.can.mockResolvedValue(true);
    mocks.subscribe.mockReturnValue(mocks.unsubscribe);
    mocks.opened.mockReturnValue(mocks.unsubscribe);
    mocks.status.mockResolvedValue({
      project: "Harbor",
      ready: true,
      services: FOUNDATION_MODULES.map(({ appId }) => ({ appId, ready: true })),
    });
    mocks.security.mockResolvedValue(initial);
    mocks.securityEditAccess.mockResolvedValue({ editableFields: initial.editableFields });
    mocks.updateSecurity.mockResolvedValue({ success: true });
  });
  afterEach(() => {
    vi.mocked(onBeforeUnmount).mock.calls[0]?.[0]();
    scope.stop();
  });
  async function mount() {
    const manager = scope.run(useHarborInfo)!;
    await vi.mocked(onMounted).mock.calls[0]![0]();
    return manager;
  }
  async function openEditor() {
    const manager = await mount();
    await manager.selectTab("security");
    await manager.openSecurityEditor();
    return manager;
  }
  function permissions(...actions: string[]) {
    mocks.subscribe.mock.calls[0]![0]({
      entries: actions.map((action) => ({ resource: "identity.security", action })),
    });
  }

  it("loads status first, reads security lazily and retains both tab snapshots", async () => {
    const manager = await mount();
    expect(manager.activeTab.value).toBe("status");
    expect(manager.aggregated.value?.foundationReadyCount).toBe(10);
    expect(mocks.security).not.toHaveBeenCalled();
    await manager.selectTab("security");
    expect(manager.security.value).toEqual(initial);
    await manager.selectTab("status");
    mocks.opened.mock.calls[0]![0]({ tab: "security" });
    expect(manager.activeTab.value).toBe("security");
    expect(mocks.status).toHaveBeenCalledOnce();
    expect(mocks.security).toHaveBeenCalledOnce();
  });

  it("opens directly on security without a grant and reacts to live grant changes", async () => {
    mocks.ready.mockResolvedValue({ params: { tab: "security" } });
    mocks.can.mockResolvedValue(false);
    const manager = await mount();
    expect(manager.activeTab.value).toBe("security");
    expect(mocks.security).not.toHaveBeenCalled();
    permissions("read");
    await nextTick();
    expect(manager.security.value).toEqual(initial);
    expect(manager.actions.edit).toBe(false);
    permissions("read", "edit");
    await manager.openSecurityEditor();
    manager.securityDraft.value!.loginFailureLimit = 8;
    await nextTick();
    permissions("read");
    await nextTick();
    expect(mocks.setDirty).toHaveBeenLastCalledWith(false);
    expect(manager.securityDraft.value).toBeUndefined();
    expect(manager.security.value).toEqual(initial);
    permissions();
    expect(manager.security.value).toBeUndefined();
    mocks.can.mockResolvedValue(true);
    await manager.refreshSecurity();
    expect(mocks.refresh).toHaveBeenCalledOnce();
    expect(manager.security.value).toEqual(initial);
  });

  it("discards a response that arrives after read permission is lost", async () => {
    const manager = await mount();
    const pending = manager.selectTab("security");
    permissions();
    await pending;
    expect(manager.security.value).toBeUndefined();
    expect(manager.actions).toEqual({ read: false, edit: false });
  });

  it("resets to the opening snapshot, validates, and reads back a partial save", async () => {
    mocks.securityEditAccess.mockResolvedValue({ editableFields: ["loginFailureLimit"] });
    const manager = await openEditor();
    expect(manager.editableFields.value).toEqual(["loginFailureLimit"]);
    manager.securityDraft.value!.loginFailureLimit = 0;
    expect(await manager.saveSecurity()).toBe(false);
    expect(mocks.updateSecurity).not.toHaveBeenCalled();
    expect(manager.toast.notice.value?.message).toContain("账号失败次数上限");
    manager.resetSecurityEditor();
    expect(manager.securityDraft.value).toEqual(values);
    expect(manager.dirty.value).toBe(false);
    expect(await manager.saveSecurity()).toBe(false);
    manager.securityDraft.value!.loginFailureLimit = 8;
    await nextTick();
    expect(mocks.setDirty).toHaveBeenLastCalledWith(true);
    mocks.security.mockResolvedValue({ ...initial, loginFailureLimit: 8 });
    const save = manager.saveSecurity();
    manager.closeSecurityEditor();
    expect(manager.editorOpen.value).toBe(true);
    expect(await manager.saveSecurity()).toBe(false);
    expect(await save).toBe(true);
    expect(mocks.updateSecurity).toHaveBeenCalledExactlyOnceWith({ loginFailureLimit: 8 });
    expect(mocks.security).toHaveBeenCalledTimes(2);
    expect(manager.security.value?.loginFailureLimit).toBe(8);
    expect(manager.editorOpen.value).toBe(false);
    expect(manager.initialSecurity.value).toBeUndefined();
    expect(manager.securityDraft.value).toBeUndefined();
    expect(mocks.setDirty).toHaveBeenLastCalledWith(false);
  });

  it.each([
    { webPasswordlessEnabled: true },
    { allowRootLogin: true, sudoElevationTtlMinutes: 30, requireMfaForSudo: true },
  ])("saves typed login and sudo policy changes %o", async (patch) => {
    const manager = await openEditor();
    Object.assign(manager.securityDraft.value!, patch);
    mocks.security.mockResolvedValue({ ...initial, ...patch });
    expect(await manager.saveSecurity()).toBe(true);
    expect(mocks.updateSecurity).toHaveBeenCalledWith(patch);
    expect(manager.security.value).toMatchObject(patch);
  });

  it.each(["preflight", "update"])("revokes only editing on %s 403", async (phase) => {
    if (phase === "preflight") mocks.securityEditAccess.mockRejectedValueOnce(denied);
    const manager = await openEditor();
    if (phase === "update") {
      mocks.updateSecurity.mockRejectedValueOnce(denied);
      manager.securityDraft.value!.loginFailureLimit = 8;
      expect(await manager.saveSecurity()).toBe(false);
    }
    expect(manager.actions).toEqual({ read: true, edit: false });
    expect(manager.security.value).toEqual(initial);
    expect(manager.securityDraft.value).toBeUndefined();
    expect(manager.editorOpen.value).toBe(false);
    expect(manager.toast.notice.value?.message).toBe(denied.message);
  });

  it("clears protected state on readback 403 while keeping status usable", async () => {
    const manager = await openEditor();
    manager.securityDraft.value!.loginFailureLimit = 8;
    mocks.security.mockRejectedValueOnce(denied);
    expect(await manager.saveSecurity()).toBe(false);
    expect(manager.security.value).toBeUndefined();
    expect(manager.securityDraft.value).toBeUndefined();
    expect(manager.actions.read).toBe(false);
    await manager.selectTab("status");
    await manager.refreshStatus();
    expect(mocks.status).toHaveBeenCalledTimes(2);
    expect(manager.aggregated.value?.ready).toBe(true);
  });

  it("retains the draft and reports a conflict without claiming success", async () => {
    const manager = await openEditor();
    manager.securityDraft.value!.loginFailureLimit = 8;
    mocks.updateSecurity.mockRejectedValueOnce(
      Object.assign(new Error("版本冲突"), { status: 409 }),
    );
    expect(await manager.saveSecurity()).toBe(false);
    expect(manager.dirty.value).toBe(true);
    expect(manager.toast.notice.value).toMatchObject({ type: "error", message: "版本冲突" });
  });

  it("clears failed status data independently of security", async () => {
    const manager = await mount();
    mocks.status.mockRejectedValueOnce(new Error("读取失败"));
    await manager.refreshStatus();
    expect(manager.aggregated.value).toBeUndefined();
    expect(manager.checkedAt.value).toBe("");
    await manager.selectTab("security");
    expect(manager.security.value).toEqual(initial);
  });
});
