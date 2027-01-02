import { type createDesktopClient } from "@mistyberry/desktop-sdk";
import { standings, type Report } from "./growth";

export const engines = ["codex", "agy", "opencode", "deepseek-harness", "cursor"] as const;
export const reasons = ["format", "scope", "rework", "rollback"] as const;

// One dependent chain. Never dispatch generated steps until the edited draft is confirmed.
export function decompose(goal: string, before: string, after: string) {
  const parts = goal
    .split(/(?:[\n；;]|然后|接着|最后|\b(?:and then|then|finally)\b)+/iu)
    .map((s) => s.trim().replace(/^[,，、]+|[,，、]+$/g, ""))
    .filter(Boolean);
  if (parts.length === 1) parts.splice(0, 1, before + parts[0], parts[0]!, after + parts[0]);
  if (!parts.length || parts.length > 4 || parts.some((s) => s.length > 1024)) return null;
  return parts.join("\n");
}

// Beta(a,b) from two independent sums of unit exponential samples.
export function recommend(
  goal: string,
  report: Pick<Report, "tasks" | "pulse">,
  random = Math.random,
) {
  const kind =
    new Map([
      ["检查依赖", "dependencies.zh"],
      ["核对文档", "documentation.zh"],
      ["检查依赖\n核对文档", "project.zh"],
      ["Check dependencies", "dependencies.en"],
      ["Review documentation", "documentation.en"],
      ["Check dependencies\nReview documentation", "project.en"],
    ]).get(
      goal
        .trim()
        .split(/[\n;；]/)
        .map((s) => s.trim())
        .filter(Boolean)
        .join("\n"),
    ) ?? "analysis";
  const gamma = (count: number) => {
    let sum = 0;
    for (let i = 0; i <= count; ++i) sum -= Math.log(Math.max(Number.MIN_VALUE, random()));
    return sum;
  };
  const groups = standings(report.tasks, report.pulse).filter(
    (r) =>
      r.eligible &&
      r.kind === kind &&
      engines.some((e) => e === r.engine) &&
      r.executor &&
      r.executor.startsWith(r.engine + " ") &&
      !r.executor.endsWith(" —") &&
      r.adopted + r.rejected > 0,
  );
  const prices = groups.map((r) => (r.cost == null ? null : r.cost / r.count));
  const maxPrice = Math.max(0, ...prices.map((c) => c ?? 0));
  const maxMs = Math.max(1, ...groups.map((r) => r.ms));
  return groups
    .map((group, i) => {
      const yes = gamma(group.adopted);
      const sample = yes / (yes + gamma(group.rejected));
      const price = prices[i];
      // Compare amounts only if every candidate has complete receipts.
      const expense = price != null && maxPrice && !prices.includes(null) ? price / maxPrice : 0;
      return { ...group, utility: sample - 0.1 * expense - (0.05 * group.ms) / maxMs };
    })
    .sort((a, b) => b.utility - a.utility)[0];
}

export async function openDelivery(
  client: Pick<ReturnType<typeof createDesktopClient>, "desktop">,
  plan: { task: string; workspace: string; operation: string; stage: string },
  port?: number,
) {
  if (
    plan.stage !== "completed" ||
    !/^dsp_[a-zA-Z0-9_-]+$/.test(plan.task) ||
    !/^[a-f0-9]{32}$/.test(plan.operation) ||
    !plan.workspace ||
    (port != null && (!Number.isInteger(port) || port < 1024 || port > 65535))
  ) {
    throw Error("invalid_delivery");
  }
  const shared = { mindWorkspace: plan.workspace };
  const result = await client.desktop.choreograph({
    rollbackOnFailure: true,
    steps: [
      { appId: "mistyberry-code", slot: "left", params: shared, focus: false },
      {
        appId: "mistyberry-agent",
        slot: port ? "top-right" : "right",
        focus: true,
        params: { ...shared, mindTask: plan.task, mindOperation: plan.operation },
      },
      ...(port
        ? [
            {
              appId: "host-ports",
              slot: "bottom-right" as const,
              focus: false,
              intent: { intent: "preview-port" as const, port },
            },
          ]
        : []),
    ],
  });
  if (!result.ok || result.rejectedAppIds.length) throw Error("layout_failed");
}
