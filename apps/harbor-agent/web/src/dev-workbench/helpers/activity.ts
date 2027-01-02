import { computed } from "vue";
import { desktopLocale } from "@mistyberry/desktop-sdk";
import type { CoalescedSessionBlock } from "../definitions/types";
type ObjectFields = Record<string, unknown>;
function fields(value: unknown): ObjectFields {
  return value && typeof value === "object" && !Array.isArray(value) ? (value as ObjectFields) : {};
}
function records(value: unknown) {
  return Array.isArray(value) ? value.map(fields) : [];
}
function text(value: unknown) {
  return typeof value === "string" ? value : "";
}
function number(value: unknown) {
  if (typeof value === "string" && /^\d+$/u.test(value)) value = Number(value);
  return typeof value === "number" && Number.isSafeInteger(value) ? value : undefined;
}
const counts = computed(() => new Intl.NumberFormat(desktopLocale.value));
export function statusName(raw: unknown) {
  switch (text(raw).toLowerCase().replaceAll("_", "")) {
    case "pending":
      return "待处理";
    case "running":
    case "inprogress":
      return "执行中";
    case "success":
    case "completed":
    case "applied":
      return "已完成";
    case "failed":
    case "error":
      return "失败";
    case "declined":
    case "rejected":
      return "已拒绝";
    case "cancelled":
    case "canceled":
      return "已取消";
    case "interrupted":
      return "已中断";
    default:
      return text(raw);
  }
}
function usageDetails(source: ObjectFields) {
  const used = number(source.used);
  const size = number(source.size);
  const last = fields(source.last);
  const total = fields(source.total);
  const entries: [string, number | undefined][] = [
    ["上下文占用", used],
    ["上下文上限", size],
    ["最近调用", number(last.totalTokens)],
    ["输入", number(last.inputTokens)],
    ["读取缓存", number(last.cachedInputTokens)],
    ["写入缓存", number(last.cacheWriteInputTokens)],
    ["输出", number(last.outputTokens)],
    ["推理输出", number(last.reasoningOutputTokens)],
    ["会话累计", number(total.totalTokens)],
    ["累计输入", number(total.inputTokens)],
    ["累计输出", number(total.outputTokens)],
    ["累计读取缓存", number(total.cachedInputTokens)],
    ["累计写入缓存", number(total.cacheWriteInputTokens)],
    ["累计推理输出", number(total.reasoningOutputTokens)],
  ];
  const recent = number(last.totalTokens);
  const summary =
    used !== undefined && size && size > 0
      ? `上下文 ${counts.value.format(used)} / ${counts.value.format(size)}`
      : recent !== undefined
        ? `最近 ${counts.value.format(recent)} tokens`
        : "";
  const items = entries.flatMap(([label, n]) =>
    n === undefined || n < 0 ? [] : [{ label, value: counts.value.format(n) }],
  );
  const receipt = fields(source.receipt);
  const call = text(receipt.invocationId);
  if (call) {
    const cost = text(receipt.cost);
    const charge = cost ? cost + " " + text(receipt.currency) : "费用待确认";
    items.push(
      { label: "场景", value: text(receipt.scene) },
      { label: "模型", value: text(receipt.model) || "未派发" },
      { label: "供应商", value: text(receipt.provider) || "未知" },
      { label: "调用编号", value: call },
      { label: "状态", value: statusName(receipt.status) },
      { label: "计费", value: charge },
    );
    if (!cost && text(receipt.costReason))
      items.push({ label: "原因", value: text(receipt.costReason) });
    return { summary: [summary, charge].filter(Boolean).join(" · "), items };
  }
  return {
    summary,
    items,
  };
}
export function activity(block: CoalescedSessionBlock) {
  const data = block.payload ?? {};
  const type = text(data.type);
  const plan = type === "plan";
  const usage = type === "usage_update";
  const steps = plan
    ? records(data.entries)
        .slice(0, 100)
        .flatMap((step) =>
          text(step.content) ? [{ text: text(step.content), status: statusName(step.status) }] : [],
        )
    : [];
  const completed = steps.filter((item) => item.status === "已完成").length;
  const changes =
    type === "turnDiff"
      ? [{ path: "本轮汇总", kind: "", diff: text(data.diff), truncated: false }]
      : records(data.changes)
          .slice(0, 32)
          .map((item) => {
            const path = text(item.path),
              move = text(item.movePath) || text(fields(item.kind).move_path);
            const kind = text(item.kind) || text(fields(item.kind).type);
            return {
              path: move ? path + " → " + move : path,
              kind,
              diff: text(item.diff),
              truncated: item.truncated === true,
            };
          });
  const title = plan
    ? "执行计划"
    : usage
      ? "模型用量"
      : type === "turnDiff"
        ? "本轮文件差异"
        : type === "fileChange"
          ? "文件变更"
          : text(data.title) ||
            text(data.command) ||
            text(data.tool) ||
            block.toolName ||
            "工具执行";
  const exit = number(data.exitCode),
    duration = number(data.durationMs);
  const stats = usage ? usageDetails(data) : { summary: "", items: [] };
  const output = plan
    ? text(data.explanation)
    : usage || type === "turnDiff"
      ? ""
      : text(data.aggregatedOutput) ||
        block.output ||
        (changes.length || block.content === title ? "" : block.content);
  return {
    plan,
    usage,
    steps,
    changes,
    title,
    stats,
    output,
    completed,
    status: plan
      ? completed + " / " + steps.length
      : usage
        ? stats.summary
        : statusName(data.status),
    truncated: data.truncated === true,
    server: text(data.server),
    duration: duration !== undefined && duration >= 0 ? counts.value.format(duration) + " ms" : "",
    exit: exit !== undefined ? "退出码 " + exit : "",
    failed: (exit !== undefined && exit !== 0) || statusName(data.status) === "失败",
  };
}
export function parsePatch(source: string, kind: string) {
  let oldLine = 1,
    newLine = 1,
    added = 0,
    removed = 0;
  const lines = source.replaceAll("\r\n", "\n").split("\n");
  if (!lines.at(-1)) lines.pop();
  const raw =
    (kind === "add" || kind === "delete") &&
    !lines.some((line) => line.startsWith("@@ ") || line.startsWith("diff --git "));
  let hunk = false;
  const rows = lines.map((line) => {
    const marker = raw ? null : /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@/u.exec(line);
    if (marker) {
      oldLine = Number(marker[1]);
      newLine = Number(marker[2]);
      hunk = true;
    }
    if (!raw && line.startsWith("diff --git ")) hunk = false;
    const header = !raw && !hunk && (line.startsWith("--- ") || line.startsWith("+++ "));
    const change = raw
      ? kind
      : header
        ? "meta"
        : line.startsWith("+")
          ? "add"
          : line.startsWith("-")
            ? "delete"
            : line.startsWith(" ")
              ? "context"
              : "meta";
    if (change === "add") added++;
    if (change === "delete") removed++;
    return {
      change,
      old: change === "delete" || change === "context" ? oldLine++ : null,
      next: change === "add" || change === "context" ? newLine++ : null,
      body: raw ? (kind === "add" ? "+" : "-") + line : line,
    };
  });
  return { rows, added, removed };
}
