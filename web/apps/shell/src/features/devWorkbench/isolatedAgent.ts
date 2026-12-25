import {
  isDevIsolatedInput,
  isEntityId,
  type DesktopDevIsolatedInput,
  type DesktopDevIsolatedPreview,
  type DesktopDevIsolatedResult,
  type DesktopDevWorkbench,
} from "@desktop/contracts";
import { watch } from "vue";

const permissions = ["dev.project/read", "dev.project/isolated", "dev.editor/read"];
const encoder = new TextEncoder();

function invalid() {
  return new Error("隔离任务的工作区、版本或文件范围无效");
}

function record(value: unknown) {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function validText(value: unknown, limit: number): value is string {
  return (
    typeof value === "string" &&
    value.length <= limit &&
    !/[\p{Cc}\p{Cf}\p{Cs}]/u.test(value.replace(/[\t\r\n]/gu, ""))
  );
}

function size(text: string) {
  const bytes = encoder.encode(text).length;
  if (bytes > 65536) throw invalid();
  return bytes;
}

function parsePreview(
  value: unknown,
  workspaceId: string,
  input: DesktopDevIsolatedInput,
): DesktopDevIsolatedPreview {
  const { runId, engine, paths } = input;
  const r = record(value);
  const { network, profile, revision } = r;
  if (
    r.workspaceId !== workspaceId ||
    r.runId !== runId ||
    r.engine !== engine ||
    typeof profile !== "string" ||
    !profile ||
    profile.length > 64 ||
    profile.trim() !== profile ||
    /[\p{Cc}\p{Cf}\p{Cs}]/u.test(profile) ||
    (network !== "offline" && network !== "proxy") ||
    typeof revision !== "string" ||
    !/^[0-9A-F]{64}$/u.test(revision) ||
    !Array.isArray(r.files) ||
    r.files.length !== paths.length
  )
    throw invalid();
  const selected = new Set(paths);
  let total = 0;
  const files = r.files.map((item) => {
    const { path, sizeBytes } = record(item);
    if (
      typeof path !== "string" ||
      !selected.delete(path) ||
      typeof sizeBytes !== "number" ||
      !Number.isSafeInteger(sizeBytes) ||
      sizeBytes < 0 ||
      sizeBytes > 65536
    )
      throw invalid();
    total += sizeBytes;
    if (total > 262144) throw invalid();
    return { path, sizeBytes };
  });
  return { workspaceId, runId, engine, network, profile, files, revision };
}

function parseResult(
  value: unknown,
  workspaceId: string,
  input: DesktopDevIsolatedInput,
  revision: string,
): DesktopDevIsolatedResult {
  const { runId, engine, paths } = input;
  const r = record(value);
  if (
    r.workspaceId !== workspaceId ||
    r.runId !== runId ||
    r.engine !== engine ||
    r.revision !== revision ||
    !validText(r.output, 32768) ||
    !Array.isArray(r.changes) ||
    r.changes.length > paths.length
  )
    throw invalid();
  const selected = new Set(paths);
  let initial = 0;
  let final = 0;
  const changes = r.changes.map((item) => {
    const { path, before, after } = record(item);
    if (
      typeof path !== "string" ||
      !selected.delete(path) ||
      !validText(before, 65536) ||
      !validText(after, 65536)
    )
      throw invalid();
    initial += size(before);
    final += size(after);
    if (initial > 262144 || final > 262144) throw invalid();
    return { path, before, after };
  });
  return { workspaceId, runId, engine, revision, output: r.output, changes };
}

export function createIsolatedAgentBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  post(path: string, body: object): Promise<unknown>;
}): Pick<DesktopDevWorkbench, "previewIsolatedAgent" | "runIsolatedAgent" | "cancelIsolatedAgent"> {
  let current: { workspaceId: string; runId: string } | undefined;
  const allowed = () =>
    !options.signal.aborted && options.active() && permissions.every((p) => options.can(p));
  async function submit(
    workspaceId: string,
    runId: string,
    action: "preview" | "run" | "cancel",
    body: object,
  ) {
    if (!isEntityId(workspaceId) || typeof runId !== "string" || !/^[a-f0-9]{32}$/u.test(runId))
      throw invalid();
    const denied = () =>
      Object.assign(new Error("没有隔离任务权限，或权限已撤销"), {
        status: 403,
        code: "FORBIDDEN",
      });
    if (!allowed()) throw denied();
    const pending = { workspaceId, runId };
    if (action !== "cancel") current = pending;
    else if (current?.workspaceId === workspaceId && current.runId === runId) current = undefined;
    // 运行中撤权后即使恢复，也不得向应用回送旧任务正文。
    let revoked = false;
    const stop = watch(
      allowed,
      (ok) => {
        if (!ok) revoked = true;
      },
      { flush: "sync" },
    );
    try {
      const value = await options.post(
        "/api/dev-agent/workspaces/" + workspaceId + "/isolated-agent/" + action,
        body,
      );
      if (revoked || !allowed()) throw denied();
      if (action !== "cancel" && current !== pending)
        throw Object.assign(new Error("隔离任务已取消或切换"), { status: 409 });
      return value;
    } finally {
      stop();
      if (current === pending) current = undefined;
    }
  }
  return {
    async previewIsolatedAgent(workspaceId, input) {
      if (!isDevIsolatedInput(input)) throw invalid();
      const snapshot = { ...input, paths: [...input.paths] };
      const value = await submit(workspaceId, snapshot.runId, "preview", snapshot);
      return parsePreview(value, workspaceId, snapshot);
    },
    async runIsolatedAgent(workspaceId, input, revision) {
      if (
        !isDevIsolatedInput(input) ||
        typeof revision !== "string" ||
        !/^[0-9A-F]{64}$/u.test(revision)
      )
        throw invalid();
      const snapshot = { ...input, paths: [...input.paths] };
      const value = await submit(workspaceId, snapshot.runId, "run", { ...snapshot, revision });
      return parseResult(value, workspaceId, snapshot, revision);
    },
    async cancelIsolatedAgent(workspaceId, runId) {
      const value = await submit(workspaceId, runId, "cancel", { runId });
      if (value !== undefined) throw invalid();
    },
  };
}
