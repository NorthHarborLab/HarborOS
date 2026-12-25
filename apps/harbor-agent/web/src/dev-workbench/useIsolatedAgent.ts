import {
  isDevIsolatedInput,
  type DesktopDevEditor,
  type DesktopDevIsolatedInput,
  type DesktopDevIsolatedPreview,
  type DesktopDevIsolatedResult,
  type DesktopDevWorkbench,
} from "@harbor/desktop-sdk";
import { computed, onScopeDispose, ref, shallowRef, watch } from "vue";
import { isConflictError, isForbiddenError } from "./helpers/validationAndState";

export interface IsolatedAgentAccess {
  api: Pick<
    DesktopDevWorkbench,
    "previewIsolatedAgent" | "runIsolatedAgent" | "cancelIsolatedAgent"
  >;
  editor: Pick<DesktopDevEditor, "readFile" | "writeFile">;
  workspaceId: string;
  root: string;
  currentPath?: string;
  defaultEngine: DesktopDevIsolatedInput["engine"];
  writable: boolean;
  dirty: boolean;
}

const singleLimit = 64 * 1024;
const totalLimit = 256 * 1024;

function matchesPreview(
  workspaceId: string,
  input: DesktopDevIsolatedInput,
  preview: DesktopDevIsolatedPreview,
) {
  const paths = new Set(input.paths);
  let total = 0;
  return (
    preview.runId === input.runId &&
    preview.engine === input.engine &&
    preview.workspaceId === workspaceId &&
    /^[A-F0-9]{64}$/u.test(preview.revision) &&
    (preview.network === "offline" || preview.network === "proxy") &&
    !!preview.profile.trim() &&
    preview.profile.length <= 64 &&
    preview.files.length === paths.size &&
    preview.files.every(
      (file) =>
        paths.delete(file.path) &&
        Number.isSafeInteger(file.sizeBytes) &&
        file.sizeBytes >= 0 &&
        file.sizeBytes <= singleLimit &&
        (total += file.sizeBytes) <= totalLimit,
    )
  );
}

function matchesResult(preview: DesktopDevIsolatedPreview, data: DesktopDevIsolatedResult) {
  if (
    data.runId !== preview.runId ||
    data.engine !== preview.engine ||
    data.workspaceId !== preview.workspaceId ||
    data.revision !== preview.revision ||
    typeof data.output !== "string" ||
    data.output.length > 32768 ||
    !Array.isArray(data.changes) ||
    data.changes.length > preview.files.length
  )
    return false;
  const sizes = new Map(preview.files.map((file) => [file.path, file.sizeBytes]));
  const encoder = new TextEncoder();
  let total = 0;
  for (const change of data.changes) {
    if (
      typeof change.before !== "string" ||
      typeof change.after !== "string" ||
      change.before === change.after ||
      encoder.encode(change.before).length !== sizes.get(change.path) ||
      !sizes.delete(change.path)
    )
      return false;
    const bytes = encoder.encode(change.after).length;
    if (bytes > singleLimit || (total += bytes) > totalLimit) return false;
  }
  return true;
}

function issueFor(error: unknown, fallback: string) {
  if (isForbiddenError(error)) return "当前账号没有执行此操作的权限，请重新核对授权。";
  if (isConflictError(error)) return "文件或运行配置已变化，请重新预览。";
  if (error && typeof error === "object" && "status" in error) {
    if (error.status === 413) return "单个文件最大 64 KiB，合计最大 256 KiB。";
    if (error.status === 503 || error.status === 404)
      return "当前工作区没有可用的隔离环境，请联系管理员检查配置。";
  }
  return fallback;
}

export function useIsolatedAgent(props: IsolatedAgentAccess, applied: () => void) {
  const { workspaceId, root, api, editor } = props;
  const engine = ref(props.defaultEngine);
  const prompt = ref("");
  const paths = ref(props.currentPath ?? "");
  const review = shallowRef<{
    input: DesktopDevIsolatedInput;
    preview: DesktopDevIsolatedPreview;
  }>();
  const result = shallowRef<DesktopDevIsolatedResult>();
  const selected = ref("");
  const change = computed(() => result.value?.changes.find((item) => item.path === selected.value));
  const saved = ref(new Set<string>());
  const confirmed = ref(false);
  const diffReady = ref(false);
  const issue = ref("");
  const notice = ref("");
  const busy = ref<"" | "preview" | "run" | "cancel" | "write">("");
  let version = 0;
  let closed = false;
  const canWrite = computed(
    () =>
      !!change.value &&
      props.writable &&
      !props.dirty &&
      !saved.value.has(selected.value) &&
      diffReady.value,
  );
  function resetReview() {
    confirmed.value = false;
    diffReady.value = false;
    issue.value = "";
    notice.value = "";
    selected.value = "";
    saved.value.clear();
    result.value = undefined;
    review.value = undefined;
  }
  function edit() {
    if (closed || busy.value) return;
    version++;
    resetReview();
  }
  function reset() {
    if (closed || busy.value) return;
    edit();
    engine.value = props.defaultEngine;
    prompt.value = "";
    paths.value = props.currentPath ?? "";
  }
  async function preview() {
    if (closed || busy.value || review.value) return;
    issue.value = "";
    notice.value = "";
    const input = {
      runId: Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
        byte.toString(16).padStart(2, "0"),
      ).join(""),
      engine: engine.value,
      prompt: prompt.value,
      paths: paths.value.split(/\r?\n/u).filter((path) => path !== ""),
    };
    if (!isDevIsolatedInput(input)) {
      issue.value =
        "请输入有效指令和 1 至 16 个不重复的相对路径。禁止隐藏文件、上级目录和凭据文件。";
      return;
    }
    const token = ++version;
    busy.value = "preview";
    try {
      const response = await api.previewIsolatedAgent(workspaceId, input);
      if (token !== version) return;
      if (!matchesPreview(workspaceId, input, response)) {
        issue.value = "返回的文件清单或工作区不匹配，请重新预览。";
        return;
      }
      review.value = { input, preview: response };
      confirmed.value = false;
    } catch (error) {
      if (token === version)
        issue.value = issueFor(error, "预览失败，请检查工作区、文件编码和配置。");
    } finally {
      if (token === version) busy.value = "";
    }
  }
  async function run() {
    const target = review.value;
    if (closed || busy.value || !target || result.value || !confirmed.value) return;
    const token = ++version;
    confirmed.value = false;
    issue.value = "";
    busy.value = "run";
    try {
      const data = await api.runIsolatedAgent(workspaceId, target.input, target.preview.revision);
      if (token !== version) return;
      if (!matchesResult(target.preview, data)) {
        resetReview();
        issue.value = "结果与本次预览不匹配，已丢弃。";
        return;
      }
      result.value = data;
      selected.value = data.changes[0]?.path ?? "";
    } catch (error) {
      if (token !== version) return;
      resetReview();
      issue.value = issueFor(error, "运行失败或超时，请核对隔离环境。请勿重复发送。");
    } finally {
      if (token === version) busy.value = "";
    }
  }
  async function cancel() {
    if (closed || busy.value !== "run" || !review.value) return;
    const id = review.value.input.runId;
    const token = ++version;
    resetReview();
    busy.value = "cancel";
    try {
      await api.cancelIsolatedAgent(workspaceId, id);
      if (token === version) notice.value = "已请求停止本次运行，后续结果将被丢弃。";
    } catch {
      if (token === version)
        issue.value = "未能确认隔离进程已停止。已丢弃后续结果，请联系管理员核对。";
    } finally {
      if (token === version) busy.value = "";
    }
  }
  async function write() {
    const item = change.value;
    if (closed || busy.value || !item || !canWrite.value || !confirmed.value) return;
    const token = ++version;
    confirmed.value = false;
    busy.value = "write";
    issue.value = "";
    notice.value = "";
    try {
      const current = await editor.readFile(root, item.path);
      if (token !== version) return;
      if (
        !canWrite.value ||
        item !== change.value ||
        current.rootPath !== root ||
        current.relativePath !== item.path ||
        current.content !== item.before ||
        current.sizeBytes !== new TextEncoder().encode(item.before).byteLength ||
        !current.etag?.trim() ||
        current.isBinary ||
        current.isTooLarge ||
        current.readOnly
      ) {
        issue.value = "磁盘原文或编辑状态已变化，未写回。请保存草稿并重新核对。";
        return;
      }
      const written = await editor.writeFile({
        rootPath: root,
        relativePath: item.path,
        content: item.after,
        expectedEtag: current.etag,
      });
      if (token !== version) return;
      if (written.relativePath !== item.path || !written.etag?.trim()) {
        issue.value = "无法核实写回结果，请检查磁盘文件。";
        return;
      }
      saved.value.add(item.path);
      notice.value = "已写回 " + item.path;
      applied();
    } catch (error) {
      if (token === version) issue.value = issueFor(error, "无法确认写回结果，请检查磁盘版本。");
    } finally {
      if (token === version) busy.value = "";
    }
  }
  watch(
    selected,
    () => {
      confirmed.value = false;
      diffReady.value = false;
      issue.value = "";
      notice.value = "";
    },
    { flush: "sync" },
  );
  watch(
    () => props.dirty,
    () => {
      confirmed.value = false;
    },
    { flush: "sync" },
  );
  function dispose() {
    if (closed) return;
    if (busy.value === "run") void cancel();
    version++;
    closed = true;
    resetReview();
    prompt.value = "";
    paths.value = "";
  }
  watch(
    [
      () => props.workspaceId,
      () => props.root,
      () => props.api,
      () => props.editor,
      () => props.writable,
    ],
    dispose,
    { flush: "sync" },
  );
  onScopeDispose(dispose);
  return {
    engine,
    prompt,
    paths,
    review,
    result,
    selected,
    change,
    saved,
    confirmed,
    diffReady,
    issue,
    notice,
    busy,
    canWrite,
    preview,
    run,
    cancel,
    write,
    edit,
    reset,
  };
}
