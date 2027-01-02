import type {
  DesktopDevSession,
  DesktopDevSessionDetail,
  DesktopDevEngineKind,
} from "@mistyberry/desktop-sdk";
export function checkEditSession(
  row: DesktopDevSession,
  workspace: string,
  receiver: { engine: DesktopDevEngineKind; model: string },
  id?: string,
) {
  if (
    (id && row.id !== id) ||
    row.workspaceId !== workspace ||
    row.engine !== receiver.engine ||
    row.model !== receiver.model ||
    row.mode !== "plan" ||
    row.archived
  )
    throw new Error("生成会话或接收模型已变化，请在会话列表中核实");
}

export function editReply(detail: DesktopDevSessionDetail) {
  if (detail.session.status !== "completed" || (detail.turns && detail.turns.length !== 1))
    throw new Error("只接受单轮已完成的生成会话");
  const events = [...detail.events].sort((a, b) => a.sequence - b.sequence);
  const users = events.filter((item) => item.kind === "user");
  if (
    users.length !== 1 ||
    events.some(
      (item, i) =>
        (item.sessionId && item.sessionId !== detail.session.id) ||
        (i > 0 && item.sequence === events[i - 1]?.sequence) ||
        (item.kind === "assistant" && item.sequence < users[0]!.sequence),
    )
  )
    throw new Error("回复与生成请求不匹配，请核对会话");
  const raw = events
    .filter((e) => e.kind === "assistant")
    .map((e) => e.content)
    .join("")
    .trim();
  if (raw.length > 64000) throw new Error("模型回复超过预览上限");
  const fenced = /^```(?:json)?\s*\n([\s\S]*?)\n```$/iu.exec(raw);
  return fenced?.[1] ?? raw;
}
