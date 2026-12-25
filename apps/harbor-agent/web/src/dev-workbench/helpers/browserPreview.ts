import type { DesktopDevBrowserPlan, DesktopDevBrowserStep } from "@harbor/desktop-sdk";

export const stepLabels = {
  visible: "等待可见",
  click: "点击",
  expect: "核对文本",
  fill: "填写",
  upload: "选择上传文件",
  download: "下载文件",
} satisfies Record<DesktopDevBrowserStep["kind"], string>;
export type StepDraft = {
  id: number;
  kind: keyof typeof stepLabels;
  target: string;
  value: string;
  file?: File;
  needsInput?: boolean;
};
export interface PreviewDraft {
  port: string;
  path: string;
  postPaths: string;
  screenshot: boolean;
  steps: StepDraft[];
}

export function validatePreview(draft: PreviewDraft, template = false) {
  if (
    !/^[0-9]{1,5}$/.test(draft.port) ||
    Number(draft.port) < 1 ||
    Number(draft.port) > 65535 ||
    [8080, 8081, 8082].includes(Number(draft.port))
  )
    return "请输入 1 到 65535 的开发端口，避开 Harbor 保留端口";
  const path = draft.path;
  if (
    path.length > 1024 ||
    !path.startsWith("/") ||
    path.startsWith("//") ||
    path !== path.trim() ||
    /[\0\r\n\\#]/.test(path) ||
    /^\/__harbor_preview/i.test(path)
  )
    return "请输入以 / 开头的站内路径，不含域名或锚点";
  const writes = postTargets(draft.postPaths);
  if (
    writes.length > 8 ||
    writes.some(
      (item) =>
        !/^\/[a-zA-Z0-9_./-]{0,511}$/.test(item) ||
        item.includes("//") ||
        /^\/__harbor_preview/i.test(item) ||
        item.split("/").some((part) => part === "." || part === ".."),
    ) ||
    new Set(writes).size !== writes.length
  )
    return "最多允许 8 个不重复的站内 POST 路径，不含查询参数或相对路径";
  if (draft.steps.length > 24) return "每次最多 24 个操作";
  let downloads = 0,
    bytes = 0;
  for (const [i, step] of draft.steps.entries()) {
    const label = "第 " + (i + 1) + " 步";
    if (
      step.target.length > 128 ||
      !/^(?:[.#]?[a-zA-Z_][a-zA-Z0-9_-]*|\[data-testid=[a-zA-Z_][a-zA-Z0-9_-]*\])$/.test(
        step.target,
      )
    )
      return (
        label + "需要单个 ID、类、标签或 [data-testid=名称]，名称使用英文、数字、下划线或短横线"
      );
    if (step.kind === "download" && ++downloads > 1) return "每次只能下载一个文件";
    if ((step.kind === "fill" || step.kind === "expect") && step.value.length > 4096)
      return label + "的文本最多 4096 个字符";
    if (!template && step.needsInput && !step.value) return label + "请重新填写模板中的文本";
    if (!template && step.kind === "upload") {
      if (!step.file) return label + "需要选择文件";
      if (step.file.size > 1048576) return label + "的文件超过 1 MiB";
      if (!/^[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}$/.test(step.file.name))
        return label + "的文件名仅支持英文、数字、下划线、短横线和点，最长 128 个字符";
      bytes += 4 * Math.ceil(step.file.size / 3);
    }
  }
  if (bytes > 2097152) return "编码后的文件总量超过 2 MiB，请减少文件";
  return "";
}

export function postTargets(text: string) {
  return text
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean);
}

export async function preparePreview(draft: PreviewDraft): Promise<DesktopDevBrowserPlan> {
  const error = validatePreview(draft);
  if (error) throw new Error(error);
  const plan: DesktopDevBrowserPlan = {
    port: Number(draft.port),
    path: draft.path,
    postPaths: postTargets(draft.postPaths),
    screenshot: draft.screenshot,
    steps: [],
  };
  for (const { kind, target, value, file } of draft.steps) {
    if (kind === "fill" || kind === "expect") plan.steps.push({ kind, target, value });
    else if (kind === "upload") {
      if (!file) throw new Error("请重新选择上传文件");
      const data = new Uint8Array(await file.arrayBuffer());
      let binary = "";
      for (let i = 0; i < data.length; i += 8192)
        binary += String.fromCharCode(...data.subarray(i, i + 8192));
      plan.steps.push({ kind, target, fileName: file.name, value: btoa(binary) });
    } else plan.steps.push({ kind, target });
  }
  if (new TextEncoder().encode(JSON.stringify(plan)).byteLength > 2097152)
    throw new Error("预览任务超过 2 MiB，请减少文件或操作");
  return plan;
}
