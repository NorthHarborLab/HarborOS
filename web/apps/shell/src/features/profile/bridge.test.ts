import { beforeEach, describe, expect, it, vi } from "vitest";
import type { AppManifest } from "@desktop/core";
import { parseCatalog } from "@desktop/core";
import { canUseProfile, createProfileBridge } from "./bridge";
import { getProfile, updateProfile } from "./api";
import { ApiError } from "../auth/api";

vi.mock("./api", () => ({ getProfile: vi.fn(), updateProfile: vi.fn() }));
const app: AppManifest = {
  id: "personal-center",
  name: "个人中心",
  description: "",
  icon: "UserRound",
  version: "1.0.0",
  entryUrl: "https://profile.example/",
  protocolVersion: 1,
  permissions: [],
  personalProfile: "edit",
  defaultSize: { width: 860, height: 600 },
  minSize: { width: 560, height: 420 },
};
const profile = {
  id: "current",
  username: "user",
  displayName: "姓名",
  email: null,
  hasAvatar: false,
};
beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(getProfile).mockResolvedValue(profile);
});

describe("self profile capabilities", () => {
  it("propagates server write denial without publishing an updated profile", async () => {
    vi.mocked(updateProfile).mockRejectedValue(
      new ApiError(403, "permission_denied", "资料写入被拒绝"),
    );
    const onProfile = vi.fn();
    const bridge = createProfileBridge({
      accountId: "current",
      active: () => true,
      can: () => true,
      onProfile,
    });
    await expect(bridge.update("姓名")).rejects.toMatchObject({
      code: "FORBIDDEN",
      message: "资料写入被拒绝",
    });
    expect(getProfile).not.toHaveBeenCalled();
    expect(onProfile).not.toHaveBeenCalled();
  });
  it("requires both manifests and respects optional read-only capability and entry permissions", () => {
    expect(canUseProfile(app, app, [], true)).toBe(true);
    expect(canUseProfile(app, { ...app, personalProfile: "read" }, [], true)).toBe(false);
    expect(canUseProfile({ ...app, personalProfile: "read" }, app, [], true)).toBe(false);
    expect(canUseProfile(app, { ...app, personalProfile: "read" }, [])).toBe(true);
    expect(canUseProfile(app, undefined, [])).toBe(false);
    expect(canUseProfile({ ...app, personalProfile: undefined }, app, [])).toBe(false);
    expect(canUseProfile(app, { ...app, permissions: ["identity.person/read"] }, [])).toBe(false);
  });
  it("rejects an unrecognized capability in installed catalogs", () => {
    expect(() =>
      parseCatalog(
        { apps: [{ ...app, personalProfile: "admin" }] },
        {
          environment: "test",
          catalogUrl: "https://shell.example/catalog",
          allowedAppOrigins: ["https://profile.example"],
        },
        "https://shell.example",
      ),
    ).toThrow();
  });
  it("blocks a read-only write before HTTP and rejects a mismatched account response", async () => {
    const onProfile = vi.fn();
    const bridge = createProfileBridge({
      accountId: "current",
      active: () => true,
      can: (edit) => !edit,
      onProfile,
    });
    await expect(bridge.update("name")).rejects.toThrow("权限");
    expect(updateProfile).not.toHaveBeenCalled();
    vi.mocked(getProfile).mockResolvedValue({ ...profile, id: "other" });
    await expect(bridge.get()).rejects.toThrow("不匹配");
    expect(onProfile).not.toHaveBeenCalled();
  });
  it("discards delayed results after sign-out or capability revocation", async () => {
    let active = true;
    let allowed = true;
    const onProfile = vi.fn();
    const bridge = createProfileBridge({
      accountId: "current",
      active: () => active,
      can: () => allowed,
      onProfile,
    });
    let resolve: (value: typeof profile) => void = () => {};
    vi.mocked(getProfile).mockImplementation(
      () =>
        new Promise((done) => {
          resolve = done;
        }),
    );
    const first = bridge.get();
    active = false;
    resolve(profile);
    await expect(first).rejects.toThrow("权限");
    active = true;
    const second = bridge.get();
    allowed = false;
    resolve(profile);
    await expect(second).rejects.toThrow("权限");
    expect(onProfile).not.toHaveBeenCalled();
  });
  it("reads back the persisted profile and prevents concurrent writes", async () => {
    let resolve: () => void = () => {};
    vi.mocked(updateProfile).mockImplementation(
      () =>
        new Promise((done) => {
          resolve = done;
        }),
    );
    const onProfile = vi.fn();
    const bridge = createProfileBridge({
      accountId: "current",
      active: () => true,
      can: () => true,
      onProfile,
    });
    const saving = bridge.update("姓名");
    await expect(bridge.update("other")).rejects.toThrow("正在保存");
    resolve();
    await expect(saving).resolves.toEqual(profile);
    expect(updateProfile).toHaveBeenCalledExactlyOnceWith("姓名", undefined);
    expect(onProfile).toHaveBeenCalledWith(profile);
  });
});

it("passes the connection abort signal and drops delayed results after close", async () => {
  const controller = new AbortController(),
    onProfile = vi.fn();
  let finish: (value: typeof profile) => void = () => {};
  vi.mocked(getProfile).mockImplementation(
    () =>
      new Promise((resolve) => {
        finish = resolve;
      }),
  );
  const bridge = createProfileBridge({
    accountId: "current",
    signal: controller.signal,
    active: () => true,
    can: () => true,
    onProfile,
  });
  const result = bridge.get();
  expect(getProfile).toHaveBeenCalledWith(controller.signal);
  controller.abort();
  finish(profile);
  await expect(result).rejects.toMatchObject({ code: "FORBIDDEN" });
  expect(onProfile).not.toHaveBeenCalled();
  await expect(bridge.update("late")).rejects.toMatchObject({ code: "FORBIDDEN" });
  expect(updateProfile).not.toHaveBeenCalled();
});
