import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import type { TerminalTarget } from "./workspaceTerminal";

export type RunStorage = Pick<
  ReturnType<typeof createDesktopClient>["storage"],
  "get" | "set" | "remove"
>;
export const purposes = { prepare: "准备依赖", start: "启动服务", test: "运行测试" } as const;
export type Purpose = keyof typeof purposes;
export type RunProfile = { command: string; port: string };
export interface Launch {
  purpose: Purpose;
  line: string;
  port?: number;
}
export type Profiles = Record<Purpose, RunProfile>;
export const emptyProfiles = (): Profiles => ({
  prepare: { command: "", port: "" },
  start: { command: "", port: "" },
  test: { command: "", port: "" },
});
const key = (target: TerminalTarget) => "run.v1." + target.id;

export function printable(text: string) {
  return !/[\p{Cc}\p{Cf}\p{Cs}\p{Zl}\p{Zp}]/u.test(text);
}
export function quote(text: string) {
  return "'" + text.replaceAll("'", "'\\''") + "'";
}

export function launchLine(root: string, profile: RunProfile, environment: string) {
  if (!root.startsWith("/") || !printable(root)) throw Error("需要可用的 Linux 绝对路径");
  if (!profile.command.trim() || profile.command.length > 1000 || !printable(profile.command))
    throw Error("请填写 1 到 1000 个字符的单行命令，移除控制字符");
  const values = new Map<string, string>();
  if (profile.port) {
    if (!/^[1-9][0-9]{0,4}$/u.test(profile.port) || Number(profile.port) > 65535)
      throw Error("端口应为 1 到 65535 的整数");
    values.set("PORT", profile.port);
  }
  for (const line of environment.split("\n")) {
    if (!line.trim()) continue;
    const at = line.indexOf("=");
    const name = line.slice(0, at);
    if (at < 1 || !/^[a-zA-Z_][a-zA-Z0-9_]*$/u.test(name) || !printable(line))
      throw Error("每行填写一个 NAME=value，移除控制字符");
    if (values.has(name)) throw Error("环境变量重复，请检查 PORT 和其他变量");
    values.set(name, line.slice(at + 1));
  }
  const exports = [...values].map(([name, value]) => name + "=" + quote(value));
  const command = [
    "cd",
    quote(root),
    "&&",
    "exec",
    "/usr/bin/env",
    ...exports,
    "/bin/sh",
    "-c",
    quote(profile.command),
  ].join(" ");
  if (new TextEncoder().encode(command).length > 3000)
    throw Error("终端输入超过 3000 字节，请缩短命令或变量");
  return command;
}

export async function readProfiles(storage: RunStorage, target: TerminalTarget) {
  const saved = await storage.get(key(target));
  const profiles = emptyProfiles();
  if (!saved) return { profiles, revision: null };
  const value = saved.value;
  if (
    !value ||
    typeof value !== "object" ||
    !("root" in value) ||
    value.root !== target.root ||
    !("projectId" in value) ||
    value.projectId !== target.projectId
  )
    throw Error("配置对应的项目或目录已变化，已阻止复用");
  for (const purpose of Object.keys(purposes) as Purpose[]) {
    const item: unknown = Reflect.get(value, purpose);
    if (
      !item ||
      typeof item !== "object" ||
      !("command" in item) ||
      typeof item.command !== "string" ||
      !("port" in item) ||
      typeof item.port !== "string"
    )
      throw Error("保存的运行配置无效");
    if (item.command || item.port)
      launchLine(target.root, { command: item.command, port: item.port }, "");
    profiles[purpose] = { command: item.command, port: item.port };
  }
  return { profiles, revision: saved.revision };
}

export async function saveProfiles(
  storage: RunStorage,
  target: TerminalTarget,
  profiles: Profiles,
  revision: number | null,
) {
  const clean = emptyProfiles();
  for (const purpose of Object.keys(purposes) as Purpose[]) {
    const { command, port } = profiles[purpose];
    if (!command && !port) continue;
    try {
      launchLine(target.root, { command, port }, "");
    } catch (error) {
      throw Error(
        purposes[purpose] + " · " + (error instanceof Error ? error.message : "请检查命令"),
      );
    }
    clean[purpose] = { command, port };
  }
  const options = { expectedRevision: revision, ttlMs: null };
  try {
    if (Object.values(clean).some((item) => item.command)) {
      await storage.set(
        key(target),
        { projectId: target.projectId, root: target.root, ...clean },
        options,
      );
    } else if (revision !== null) {
      await storage.remove(key(target), { expectedRevision: revision });
    }
  } catch (error) {
    if (error && typeof error === "object" && "code" in error && error.code === "CONFLICT")
      throw Error("另一窗口已修改配置，请重新打开后核对");
    throw Error("未能保存运行配置，请检查桌面存储");
  }
}
