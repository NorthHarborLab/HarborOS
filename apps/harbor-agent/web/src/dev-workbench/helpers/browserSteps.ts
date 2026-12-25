import type { DesktopDevBrowserPlan } from "@harbor/desktop-sdk";
import { stepLabels, validatePreview, type PreviewDraft, type StepDraft } from "./browserPreview";

const schema = "harbor.browser.steps.v1";
const limit = 64 * 1024;

export function copyPreview(draft: PreviewDraft): PreviewDraft {
  return { ...draft, steps: draft.steps.map((step) => ({ ...step })) };
}

export function exportSteps(plan: DesktopDevBrowserPlan) {
  return new TextEncoder().encode(
    JSON.stringify(
      {
        schema,
        port: plan.port,
        path: plan.path.split("?")[0],
        screenshot: plan.screenshot,
        postPaths: plan.postPaths,
        steps: plan.steps.map(({ kind, target }) => ({ kind, target })),
      },
      null,
      2,
    ),
  );
}

function invalid(): never {
  throw new Error("步骤模板无效，请选择工作台导出的 JSON 文件");
}
function fields(value: unknown, keys: string[]): Record<string, unknown> {
  if (
    !value ||
    typeof value !== "object" ||
    Array.isArray(value) ||
    Object.keys(value).length !== keys.length ||
    keys.some((key) => !Object.hasOwn(value, key))
  )
    invalid();
  return value as Record<string, unknown>;
}
function action(value: unknown): value is StepDraft["kind"] {
  return typeof value === "string" && Object.hasOwn(stepLabels, value);
}
export async function importSteps(file: File): Promise<PreviewDraft> {
  if (file.size > limit) throw new Error("步骤模板不能超过 64 KiB");
  const data = fields(JSON.parse(await file.text()), [
    "schema",
    "port",
    "path",
    "screenshot",
    "postPaths",
    "steps",
  ]);
  const { port, path, screenshot, postPaths, steps } = data;
  if (
    data.schema !== schema ||
    typeof port !== "number" ||
    !Number.isInteger(port) ||
    typeof path !== "string" ||
    path.includes("?") ||
    typeof screenshot !== "boolean" ||
    !Array.isArray(postPaths) ||
    postPaths.some((s: unknown) => typeof s !== "string" || !s || /\s/.test(s)) ||
    !Array.isArray(steps) ||
    steps.length > 24
  )
    invalid();
  const draft: PreviewDraft = {
    port: String(port),
    path,
    screenshot,
    postPaths: postPaths.join("\n"),
    steps: steps.map((value: unknown, i: number) => {
      const { kind, target } = fields(value, ["kind", "target"]);
      if (!action(kind) || typeof target !== "string") invalid();
      return {
        id: i + 1,
        kind,
        target,
        value: "",
        needsInput: kind === "expect" || kind === "fill",
      };
    }),
  };
  if (validatePreview(draft, true)) invalid();
  return draft;
}
