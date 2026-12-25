import { describe, it, expect, vi } from "vitest";
import {
  emptyProfiles,
  launchLine,
  readProfiles,
  saveProfiles,
  type RunStorage,
} from "./helpers/runProfiles";

const target = { projectId: "one", id: "main", root: "/tmp/a b" };
const profile = { command: "echo '$PORT'", port: "9011" };
function store() {
  return { get: vi.fn(), set: vi.fn(), remove: vi.fn() } satisfies RunStorage;
}

describe("手动运行工作区命令", () => {
  it("对工作区路径、参数和环境值分别做单引号转义", () => {
    const result = launchLine("/tmp/a'b", profile, "NAME=Li's $(pwd)=1\nOTHER=");
    expect(result).toBe(
      "cd '/tmp/a'\\''b' && exec /usr/bin/env PORT='9011' NAME='Li'\\''s $(pwd)=1' OTHER='' /bin/sh -c 'echo '\\''$PORT'\\'''",
    );
  });
  it("不向伪终端发送控制字符、空行、双向控制或超长编码", () => {
    for (const command of [
      "",
      "  ",
      "ls\nwhoami",
      "hi\r",
      "x\t",
      "bad\u001b",
      "a\u202eb",
      "字".repeat(999),
    ]) {
      expect(() => launchLine(target.root, { ...profile, command }, "")).toThrow();
    }
    for (const path of ["./tmp", "/tmp/a\n", "/tmp/\u007f"])
      expect(() => launchLine(path, profile, "")).toThrow();
  });
  it("校验端口、变量名和重复项", () => {
    for (const port of ["0", "65536", "-80", "123;", " 10", "1e3"])
      expect(() => launchLine(target.root, { ...profile, port }, "")).toThrow();
    for (const env of ["PORT=1", "FOO=a\nFOO=b", "1name=x", "A=a\r", "A", "A B=c", "-i="])
      expect(() => launchLine(target.root, profile, env)).toThrow();
    expect(launchLine(target.root, { ...profile, port: "" }, "")).not.toContain("PORT=");
  });
  it("只存储明确字段，更新和清空附带读取时的版本", async () => {
    const db = store();
    db.get.mockResolvedValueOnce(null);
    const { profiles, revision } = await readProfiles(db, target);
    expect(profiles).toEqual(emptyProfiles());
    const draft = { ...profile, environment: "UNSAVED" };
    profiles.start = draft;
    await saveProfiles(db, target, profiles, revision);
    const stored = {
      ...emptyProfiles(),
      root: target.root,
      projectId: target.projectId,
      start: profile,
    };
    expect(db.set).toHaveBeenCalledWith("run.v1.main", stored, {
      ttlMs: null,
      expectedRevision: null,
    });
    db.get.mockResolvedValueOnce({ value: stored, revision: 42 });
    const loaded = await readProfiles(db, target);
    expect(loaded.profiles.start).toEqual(profile);
    await saveProfiles(db, target, emptyProfiles(), loaded.revision);
    expect(db.remove).toHaveBeenCalledWith("run.v1.main", { expectedRevision: 42 });
  });
  it("隔离工作树、目录变化和损坏的存储值", async () => {
    const db = store();
    const value = { ...emptyProfiles(), root: target.root, projectId: target.projectId };
    for (const bad of [
      undefined,
      { ...value, root: "/tmp/b" },
      { ...value, projectId: "other" },
      { ...value, test: {} },
      { ...value, start: { ...profile, command: "a\r" } },
    ]) {
      db.get.mockResolvedValueOnce({ revision: 2, value: bad });
      await expect(readProfiles(db, { ...target, id: "alt" })).rejects.toThrow();
      expect(db.get).toHaveBeenCalledWith("run.v1.alt");
    }
    expect(db.set).not.toHaveBeenCalled();
  });
  it("并发修改不覆盖，未通过校验时不写入", async () => {
    const db = store();
    db.set.mockRejectedValueOnce({ code: "CONFLICT" });
    await expect(
      saveProfiles(db, target, { ...emptyProfiles(), test: profile }, 8),
    ).rejects.toThrow("另一窗口");
    await expect(
      saveProfiles(db, target, { ...emptyProfiles(), prepare: { command: "", port: "1" } }, 8),
    ).rejects.toThrow("准备依赖");
    expect(db.set).toHaveBeenCalledTimes(1);
  });
});
