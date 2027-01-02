import type { DesktopDevPendingApproval } from "@mistyberry/desktop-sdk";
import type { CoalescedSessionBlock } from "../definitions/types";

interface ActivityRow {
  sequence: number;
  action: string;
  status: string;
}
interface MemberRow {
  alias: string;
  status: string;
  sequence: number;
}

function memberStatus(value: unknown) {
  switch (value) {
    case "pendingInit":
      return "初始化中";
    case "running":
      return "执行中";
    case "interrupted":
      return "已中断";
    case "completed":
      return "已完成";
    case "errored":
      return "出错";
    case "shutdown":
      return "已关闭";
    case "notFound":
      return "未找到";
    default:
      return "";
  }
}
function operation(value: unknown) {
  switch (value) {
    case "pending":
      return "待处理";
    case "inProgress":
    case "in_progress":
      return "执行中";
    case "completed":
      return "已完成";
    case "failed":
      return "失败";
    case "interrupted":
      return "已中断";
    default:
      return "未报告";
  }
}

export function nativeTeam(blocks: readonly CoalescedSessionBlock[], engine: string) {
  const members = new Map<string, MemberRow>();
  const activities: ActivityRow[] = [];
  let swarm = false;
  let partial = false;

  for (const block of blocks) {
    const payload = block.payload;
    if (engine === "agy" && block.kind === "user") {
      swarm = /^\/swarm(?:\s|$)/u.test(block.content.trimStart());
      if (swarm)
        activities.push({ sequence: block.startSequence, action: "/swarm", status: "用户请求" });
    }
    if (block.kind !== "tool" || !payload) continue;
    if (
      engine === "agy" &&
      swarm &&
      (payload.type === "tool_call" || payload.type === "tool_call_update")
    ) {
      activities.push({
        sequence: block.startSequence,
        action: "本轮工具",
        status: operation(payload.status),
      });
    }
    if (
      engine !== "codex" ||
      payload.type !== "dev.codex.members" ||
      !Array.isArray(payload.members)
    )
      continue;
    const title = typeof payload.title === "string" ? payload.title : "";
    activities.push({
      sequence: block.startSequence,
      action: title.slice(0, 32) || "协作操作",
      status: operation(payload.status),
    });
    partial ||= payload.truncated === true || payload.members.length > 64;
    for (const entry of payload.members.slice(0, 64)) {
      if (!entry || typeof entry.alias !== "string" || !/^[A-F0-9]{16}$/u.test(entry.alias))
        continue;
      const next = memberStatus(entry.state);
      if (!next && members.has(entry.alias)) continue;
      members.delete(entry.alias);
      members.set(entry.alias, {
        alias: entry.alias,
        status: next || "状态未报告",
        sequence: block.startSequence,
      });
      if (members.size > 128) {
        members.delete(members.keys().next().value!);
        partial = true;
      }
    }
  }
  return {
    members: Array.from(members.values()).reverse(),
    activities: activities.slice(-64).reverse(),
    partial: partial || activities.length > 64,
  };
}

export function isMemberRequest(request?: Pick<DesktopDevPendingApproval, "kind"> | null) {
  return request?.kind === "member-command" || request?.kind === "member-fileChange";
}

export function memberIdentity(
  request?: Pick<DesktopDevPendingApproval, "kind" | "payload" | "command"> | null,
) {
  const value = request?.payload?.memberAlias;
  if (!isMemberRequest(request) || typeof value !== "string" || !/^[A-F0-9]{16}$/u.test(value))
    return "";
  if (request?.kind === "member-command" && !request.command?.trim()) return "";
  return value;
}
