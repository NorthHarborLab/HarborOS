import {
  isDevIsolatedInput,
  type DesktopDevEditor,
  type DesktopDevIsolatedInput,
  type DesktopDevIsolatedPreview,
  type DesktopDevIsolatedResult,
  type DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { computed, onScopeDispose, ref, shallowRef, watch } from "vue";
import { agentFeedback, tFeedback } from "./agentFeedback";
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
  if (isForbiddenError(error)) return tFeedback("isolatedForbidden");
  if (isConflictError(error)) return tFeedback("isolatedConflict");
  if (error && typeof error === "object" && "status" in error) {
    if (error.status === 413) return tFeedback("isolatedTooLarge");
    if (error.status === 503 || error.status === 404) return tFeedback("isolatedUnavailable");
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
  const busy = ref<"" | "preview" | "run" | "cancel" | "write">("");
  let version = 0;
  let closed = false;
  function reportIssue(msg: string) {
    issue.value = msg;
    void agentFeedback.tip.error(msg);
  }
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
    const input = {
      runId: Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
        byte.toString(16).padStart(2, "0"),
      ).join(""),
      engine: engine.value,
      prompt: prompt.value,
      paths: paths.value.split(/\r?\n/u).filter((path) => path !== ""),
    };
    if (!isDevIsolatedInput(input)) {
      reportIssue(tFeedback("isolatedInvalidInput"));
      return;
    }
    const token = ++version;
    busy.value = "preview";
    try {
      const response = await api.previewIsolatedAgent(workspaceId, input);
      if (token !== version) return;
      if (!matchesPreview(workspaceId, input, response)) {
        reportIssue(tFeedback("isolatedPreviewMismatch"));
        return;
      }
      review.value = { input, preview: response };
      confirmed.value = false;
    } catch (error) {
      if (token === version) reportIssue(issueFor(error, tFeedback("isolatedPreviewFailed")));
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
        reportIssue(tFeedback("isolatedResultMismatch"));
        return;
      }
      result.value = data;
      selected.value = data.changes[0]?.path ?? "";
    } catch (error) {
      if (token !== version) return;
      resetReview();
      reportIssue(issueFor(error, tFeedback("isolatedRunFailed")));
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
      if (token === version) void agentFeedback.tip.info(tFeedback("isolatedStoppedNotice"));
    } catch {
      if (token === version) reportIssue(tFeedback("isolatedCancelUnconfirmed"));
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
        reportIssue(tFeedback("isolatedDiskChanged"));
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
        reportIssue(tFeedback("isolatedWriteUnverified"));
        return;
      }
      saved.value.add(item.path);
      void agentFeedback.tip.success(tFeedback("isolatedWrittenNotice", { path: item.path }));
      applied();
    } catch (error) {
      if (token === version) reportIssue(issueFor(error, tFeedback("isolatedWriteFailed")));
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
