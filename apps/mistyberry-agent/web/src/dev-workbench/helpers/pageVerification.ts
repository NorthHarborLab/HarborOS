import { tAgent as t } from "../agentLocale";

export const stepKinds = ["visible", "click", "fill", "expect"] as const;
export type StepKind = (typeof stepKinds)[number];
export interface Step {
  kind: StepKind;
  target: string;
  value?: string;
}
export interface Plan {
  port: number;
  path: string;
  steps: Step[];
  screenshot: boolean;
}
export interface Report {
  runId: string;
  workspaceId: string;
  sessionId: string;
  createdAt: string;
  code: string;
  port: number;
  total: number;
  elapsedMs: number;
  results: { kind: StepKind; code: string; elapsedMs: number }[];
  network: { requests: number; blocked: number; errors: number; bytes: number };
  console: { errors: number; warnings: number };
  before?: string | null;
  after?: string | null;
}
export interface Grant {
  runId: string;
  expires: number;
}

export function stepName(kind: StepKind) {
  return {
    visible: t("等待可见", "Wait for visible"),
    click: t("点击", "Click"),
    fill: t("填写", "Fill"),
    expect: t("核对文本", "Expect text"),
  }[kind];
}
export function resultLabel(code: string) {
  const labels: Record<string, string> = {
    ok: t("通过", "Passed"),
    loading: t("页面未就绪", "Page not ready"),
    navigation: t("页面无法加载", "Could not load page"),
    ambiguous: t("目标不唯一", "Multiple matches"),
    hidden: t("目标不可见", "Hidden"),
    covered: t("目标被遮挡", "Covered"),
    changed: t("目标已变化", "Target changed"),
    restricted: t("不支持此控件", "Restricted control"),
    missing: t("未找到目标", "Not found"),
    mismatch: t("文本不匹配", "Text mismatch"),
    capture: t("无法生成截图", "Screenshot unavailable"),
  };
  return Object.hasOwn(labels, code) ? labels[code]! : t("未完成", "Incomplete");
}
export function needsText(kind: StepKind) {
  return kind === "fill" || kind === "expect";
}

export function validatePlan(plan: Plan): string {
  if (!Number.isInteger(plan.port) || plan.port < 1024 || plan.port > 65535)
    return t("请输入 1024 到 65535 之间的开发端口", "Use a development port from 1024 to 65535");
  try {
    const path = decodeURIComponent(plan.path.split("?")[0] ?? "");
    if (
      plan.path.length > 2048 ||
      !plan.path.startsWith("/") ||
      /[\p{Cc}#\\]/u.test(plan.path) ||
      plan.path.trim() !== plan.path ||
      !path.startsWith("/") ||
      path.includes("//") ||
      /[\p{Cc}\\%]/u.test(path) ||
      /^\/_mistyberry/i.test(path) ||
      path.split("/").some((p) => p === "." || p === "..")
    )
      throw Error();
  } catch {
    return t(
      "路径必须以 / 开头，不含域名、相对段或锚点",
      "Use a path starting with / without hosts, relative segments or fragments",
    );
  }
  if (plan.steps.length > 12) return t("最多 12 步", "Up to 12 steps");
  for (const [index, step] of plan.steps.entries()) {
    const where = t("第 " + (index + 1) + " 步", "Step " + (index + 1)) + " · ";
    if (
      !stepKinds.includes(step.kind) ||
      step.target.length > 128 ||
      !/^(?:[.#]?[A-Za-z_][A-Za-z0-9_-]*|\[data-testid=[A-Za-z_][A-Za-z0-9_-]*\])$/.test(
        step.target,
      )
    )
      return (
        where +
        t(
          "请使用单个标签、#id、.class 或 [data-testid=name]",
          "Use one tag, #id, .class or [data-testid=name]",
        )
      );
    if (
      needsText(step.kind)
        ? !step.value?.trim() || step.value.length > 512 || /\p{Cc}/u.test(step.value)
        : step.value !== undefined
    )
      return where + t("请核对文本，最多 512 个字符", "Check the text, up to 512 characters");
  }
  return "";
}

function malformed(): never {
  throw new Error(t("无法识别验证计划，请核对格式和操作", "Check the plan format and actions"));
}
function fields(value: unknown, allowed: string[]): value is Record<string, unknown> {
  return (
    !!value &&
    typeof value === "object" &&
    !Array.isArray(value) &&
    Object.keys(value).every((key) => allowed.includes(key))
  );
}

// Suggested steps are data only. They never carry an approval, workspace, or permission to capture.
export function readPlan(raw: string, source: "message" | "template"): Plan {
  if (raw.length > 65536) malformed();
  const matches =
    source === "message"
      ? Array.from(raw.matchAll(/^\x60{3}mistyberry-browser[ \t]*\r?\n([\s\S]*?)^\x60{3}[ \t]*\r?$/gm))
      : [];
  let parsed: unknown;
  try {
    parsed = JSON.parse(source === "template" ? raw : matches.length === 1 ? matches[0]![1]! : "");
  } catch {
    malformed();
  }
  if (
    !fields(
      parsed,
      source === "template" ? ["schema", "port", "path", "steps"] : ["port", "path", "steps"],
    ) ||
    (source === "template" && parsed.schema !== "mistyberry.page-check.v1") ||
    typeof parsed.port !== "number" ||
    typeof parsed.path !== "string" ||
    !Array.isArray(parsed.steps)
  )
    malformed();
  const steps: Step[] = parsed.steps.map((item) => {
    if (
      !fields(item, ["kind", "target", "value"]) ||
      typeof item.target !== "string" ||
      !stepKinds.some((kind) => kind === item.kind) ||
      (item.value !== undefined && typeof item.value !== "string")
    )
      malformed();
    const kind = item.kind as StepKind;
    if (source === "template" && item.value !== undefined) malformed();
    return {
      kind,
      target: item.target,
      ...(source === "template" && needsText(kind)
        ? { value: "" }
        : item.value !== undefined
          ? { value: item.value }
          : {}),
    };
  });
  const plan = { port: parsed.port, path: parsed.path, screenshot: false, steps };
  const issue = validatePlan(
    source === "message"
      ? plan
      : { ...plan, steps: steps.map((s) => (needsText(s.kind) ? { ...s, value: "_" } : s)) },
  );
  if (issue) throw Error(issue);
  return plan;
}
export function templateFile(plan: Plan) {
  return new TextEncoder().encode(
    JSON.stringify(
      {
        schema: "mistyberry.page-check.v1",
        port: plan.port,
        path: plan.path.split("?")[0],
        steps: plan.steps.map(({ kind, target }) => ({ kind, target })),
      },
      null,
      2,
    ),
  );
}
export function reportText(row: Report) {
  const details = row.results.map(
    (r, i) =>
      i + 1 + ". " + stepName(r.kind) + " · " + resultLabel(r.code) + " (" + r.elapsedMs + " ms)",
  );
  return [
    t("开发页面验证", "Page verification") + " · " + row.port + " · " + resultLabel(row.code),
    ...details,
    t("请求失败", "Request errors") +
      " " +
      row.network.errors +
      " · " +
      t("已拦截", "Blocked") +
      " " +
      row.network.blocked +
      " · " +
      t("控制台错误", "Console errors") +
      " " +
      row.console.errors,
  ].join("\n");
}
export function screenshotFile(raw: string) {
  if (raw.length > 699052 || !raw.startsWith("/9j/") || !/^[\w+/]+=*$/.test(raw)) malformed();
  const bytes = Uint8Array.from(atob(raw), (x) => x.charCodeAt(0));
  if (bytes.length > 524288 || bytes.at(-2) !== 255 || bytes.at(-1) !== 217) malformed();
  return new File([bytes], "page-check.jpg", { type: "image/jpeg" });
}
