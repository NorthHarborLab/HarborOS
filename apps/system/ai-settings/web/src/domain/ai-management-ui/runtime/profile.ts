import type { DesktopAiCliEngineCode, DesktopAiCliCatalog } from "@mistyberry/desktop-sdk";
import type { useAiSettingsManagement } from "../useAiSettingsManagement";
import { t } from "./labels";

export type Manager = ReturnType<typeof useAiSettingsManagement>;
export type Target = DesktopAiCliEngineCode;
export const targets: Target[] = ["codex", "agy", "opencode", "deepseek-harness", "cursor"];
export const names = {
  codex: "Codex",
  agy: "Antigravity (agy)",
  opencode: "OpenCode",
  "deepseek-harness": "DeepSeek Harness",
  cursor: "Cursor",
  api: "API",
};
export const sections = ["engines", "skills", "mcp", "sync", "auth"] as const;
export type Section = (typeof sections)[number];
export const isSection = (id: unknown): id is Section => sections.some((key) => id === key);

export interface Engine {
  id: Target | "api";
  protocol: string;
  skills: string | null;
  mcp: string | null;
  bearerTokenEnv: boolean;
  features: string[];
}
interface Resource {
  name: string;
  targets: Target[];
}
export interface Skill extends Resource {
  description: string;
  body: string;
  variants?: Partial<Record<Target, string>>;
  files?: Record<string, string>;
}
export interface Server extends Resource {
  url?: string;
  bearerTokenEnv?: string;
  command?: string;
  args?: string[];
}
export type Entry = Skill | Server;
export type Kind = "skills" | "mcp";
export interface Profile {
  schema: 1;
  skills: Skill[];
  mcp: Server[];
}
export interface Snapshot {
  version: string;
  profile: Profile;
  engines: Engine[];
  canWrite: boolean;
}
export interface Plan {
  reviewId?: string;
  blocked?: boolean;
  resources?: {
    target: Target;
    name: string;
    kind: Kind;
    file?: string;
    authorized: boolean;
    managed: boolean;
    state: "grant" | "revoke" | "update" | "synced" | "conflict";
  }[];
  changes: { file: string; action: "create" | "remove" | "update" }[];
  inventory: { skills: string[]; mcp: Partial<Record<Target, string[]>> };
}

export function validEntry(item: Entry, existing: Entry[], index: number): string {
  if (!/^[a-zA-Z0-9][a-zA-Z0-9_-]{0,79}$/.test(item.name)) return t("badName");
  if (existing.some((row, i) => i !== index && row.name.toLowerCase() === item.name.toLowerCase()))
    return t("duplicate");
  if (!item.targets.length || item.targets.some((target) => !targets.includes(target)))
    return t("pickTargets");
  if ("body" in item) {
    if (
      item.targets.includes("opencode") &&
      (item.name.length > 64 || !/^[a-z0-9]+(-[a-z0-9]+)*$/.test(item.name))
    )
      return t("openCodeName");
    if (!item.description.trim() || !item.body.trim()) return t("skillRequired");
    if (Object.values(item.variants ?? {}).some((text) => !text.trim())) return t("emptyVariant");
    if (
      [item.body, ...Object.values(item.variants ?? {}), ...Object.values(item.files ?? {})].some(
        (text) => text.includes("PRIVATE KEY-----"),
      )
    )
      return t("noSecrets");
    return "";
  }
  if (
    item.targets.includes("deepseek-harness") &&
    (item.name.length > 32 || (item.url === undefined && !item.command?.startsWith("/")))
  )
    return t("deepSeekServer");
  if (item.url !== undefined) {
    let url: URL;
    try {
      url = new URL(item.url);
    } catch {
      return t("badUrl");
    }
    if (
      !(
        url.protocol === "https:" ||
        (url.protocol === "http:" && ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname))
      ) ||
      url.username ||
      url.password ||
      item.url.includes("?") ||
      item.url.includes("#")
    )
      return t("badUrl");
    if (
      item.bearerTokenEnv &&
      (item.targets.some((id) => id !== "codex") ||
        !/^[A-Za-z_][A-Za-z_0-9]{0,127}$/.test(item.bearerTokenEnv))
    )
      return t("badBearer");
  } else {
    if (!item.command || !/^(?:\/[^\r\n]+|[A-Za-z0-9_.][A-Za-z0-9._-]*)$/.test(item.command))
      return t("badCommand");
    if (
      item.args?.some((arg) =>
        /password|api[-_]key|secret|token|authorization|PRIVATE KEY-----/i.test(arg),
      )
    )
      return t("noSecrets");
  }
  return "";
}

export function updated(profile: Profile, kind: Kind, index: number, value?: Entry): Profile {
  const list: Entry[] = [...profile[kind]];
  if (value) {
    if (index === -1) list.push(value);
    else list[index] = value;
  } else if (index >= 0) list.splice(index, 1);
  return { ...profile, [kind]: list };
}

// Native inventory is authoritative, including entries previously installed from the CLI.
export function withdrawals(plan: Plan, current: Snapshot) {
  const missing: { kind: Kind; target: Target; name: string }[] = [];
  for (const target of targets) {
    const root = current.engines.find((engine) => engine.id === target)?.skills;
    const owned = {
      mcp: plan.inventory.mcp[target] ?? [],
      skills: [
        ...new Set(
          plan.inventory.skills
            .filter((path) => root && path.startsWith(root + "/"))
            .map((path) => path.slice((root?.length ?? 0) + 1).split("/")[0]!),
        ),
      ],
    };
    for (const kind of ["skills", "mcp"] as const)
      for (const name of owned[kind])
        if (
          !current.profile[kind].some((item) => item.name === name && item.targets.includes(target))
        )
          missing.push({ kind, target, name });
  }
  return missing;
}

export function authState(catalog?: DesktopAiCliCatalog): "unknown" | "signIn" | "authenticated" {
  if (!catalog) return "unknown";
  if (catalog.loginRequired) return "signIn";
  return catalog.quotas?.length || (catalog.accountType && catalog.accountType !== "unknown")
    ? "authenticated"
    : "unknown";
}

export async function request<T>(
  manager: Manager,
  operation: "" | "save" | "plan" | "apply",
  input?: object,
): Promise<T> {
  const client = manager.client;
  if (operation === "save" || operation === "apply") {
    const status = await client.sudo.status();
    if (!status.elevated && !(await client.sudo.requestElevation(t("sudoReason"))).elevated)
      throw new Error(t("sudoReason"));
  }
  const response = await client.appBackend.request({
    method: input ? "POST" : "GET",
    path: operation ? "/management/" + operation : "/management",
    headers: {
      "Accept-Language": document.documentElement.lang || navigator.language,
      "Content-Type": "application/json",
    },
    ...(input ? { body: JSON.stringify(input) } : {}),
  });
  if (response.status < 200 || response.status >= 300) {
    let message = "";
    try {
      message = JSON.parse(response.bodyText).message;
    } catch {
      /* Non-JSON gateway error. */
    }
    throw new Error(message || t("unavailable"));
  }
  return JSON.parse(response.bodyText) as T;
}
