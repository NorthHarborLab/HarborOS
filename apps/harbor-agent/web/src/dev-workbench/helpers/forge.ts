import type {
  DesktopDevForgeIntent,
  DesktopDevForgeKind,
  DesktopDevForgeRepository,
  DesktopDevForgeResult,
  DesktopDevForgeWrite,
} from "@mistyberry/desktop-sdk";

export const forgeKinds = { issue: "Issue", pull: "合并请求", run: "CI 运行" } as const;
export type ForgeDraft = { title: string; body: string; source: string; destination: string };
export function emptyForgeDraft(branch: string): ForgeDraft {
  return { title: "", body: "", source: branch, destination: "" };
}
export function forgeIntent(
  repo: DesktopDevForgeRepository,
  kind: DesktopDevForgeKind,
  fields: ForgeDraft,
  runId?: string,
): DesktopDevForgeIntent {
  if (!repo.writable) throw Error("当前仓库只读");
  const target = repo.id;
  if (kind === "run") {
    if (!runId || !/^[1-9]\d{0,18}$/u.test(runId)) throw Error("请选择有效的流水线");
    return { kind, target, runId };
  }
  let title = fields.title.trim();
  const body = fields.body;
  if (!title || /[\p{Cc}\p{Cf}]/u.test(title)) throw Error("请填写单行标题");
  if (body.length > 8000) throw Error("正文不能超过 8000 个字符");
  if (body.includes("\0")) throw Error("请移除正文中的空字符");
  if (kind === "pull" && repo.provider === "gitlab" && !/^Draft:/iu.test(title))
    title = "Draft: " + title;
  if (kind === "pull" && repo.provider === "gitea" && !/^WIP:/iu.test(title))
    title = "WIP: " + title;
  if (title.length > 180)
    throw Error(
      title === fields.title.trim()
        ? "标题不能超过 180 个字符"
        : "标题含草稿前缀不能超过 180 个字符",
    );
  if (kind === "issue") return { kind, target, title, body };
  const source = fields.source.trim(),
    destination = fields.destination.trim();
  if (source.length > 180) throw Error("源分支名不能超过 180 个字符");
  if (destination.length > 180) throw Error("目标分支名不能超过 180 个字符");
  if (!source || !destination || source === destination)
    throw Error("请填写不同的源分支和目标分支");
  return { kind, target, title, body, source, destination };
}
export function confirmForge(
  intent: DesktopDevForgeIntent,
  review: DesktopDevForgeResult,
  now: number,
): DesktopDevForgeWrite {
  if (!review.ticket || review.target !== intent.target || !(Date.parse(review.expiresAt) > now))
    throw Error("预览已失效，请重新核对");
  return { ...intent, action: "confirm", ticket: review.ticket };
}
