import type { createDesktopClient, DesktopDevSession } from "@mistyberry/desktop-sdk";
import type { InlineEdit } from "@mistyberry/dev-editor/helpers/inlineEdit";
import { ref, shallowRef, onScopeDispose } from "vue";
import {
  checkEditSession,
  editInput,
  editReply,
  replacementFrom,
  type EditingModel,
} from "./helpers/inlineEdit";
import type { NextPatch } from "@mistyberry/dev-editor/helpers/nextEdit";
import { defaultNextInstruction, parseNextPatch } from "./helpers/nextEdit";
import type { EditorTarget } from "./helpers/editorQuote";
import { createTurnSubmissions } from "./helpers/turnSubmission";
import { formatErrorMessage, isSessionActive } from "./helpers/validationAndState";

type Client = ReturnType<typeof createDesktopClient>;
export interface EditContext {
  client: {
    devEditor: Pick<Client["devEditor"], "readFile">;
    devWorkbench: Pick<
      Client["devWorkbench"],
      "sessionDetail" | "createSession" | "interruptSession"
    >;
  };
  file: InlineEdit;
  workspace: EditorTarget;
  receiver: EditingModel;
}

export function useInlineEdit(
  context: EditContext,
  publish: (session: DesktopDevSession) => void,
  applied: () => void,
) {
  const { client, file, workspace, receiver } = context;
  const api = client.devWorkbench;
  const instruction = ref(file.cursor ? defaultNextInstruction : "");
  const patch = shallowRef<NextPatch>();
  const busy = ref(false);
  const running = ref(false);
  const issue = ref("");
  const charge = ref("");
  const replacement = ref<string>();
  const session = shallowRef<DesktopDevSession>();
  const requests = createTurnSubmissions();
  let generation = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  onScopeDispose(() => {
    generation++;
    clearTimeout(timer);
  });

  async function verify() {
    if (!file.valid()) throw new Error("编辑缓冲区已变化，请重新选取代码");
    const current = await client.devEditor.readFile(workspace.root, file.path);
    if (
      current.rootPath !== workspace.root ||
      current.relativePath !== file.path ||
      current.readOnly ||
      current.isBinary ||
      current.isTooLarge ||
      !current.etag ||
      current.etag !== file.etag ||
      !file.valid()
    )
      throw new Error("文件已发生变化或不可写，请关闭并核对磁盘版本");
  }
  function report(error: unknown) {
    issue.value = formatErrorMessage(error, "操作未确认，请核对会话");
  }
  async function poll(token: number, id: string) {
    try {
      const detail = await api.sessionDetail(id);
      if (token !== generation) return;
      const row = detail.session;
      checkEditSession(row, workspace.id, receiver, id);
      session.value = row;
      publish(row);
      running.value = isSessionActive(row.status);
      if (running.value) {
        if (row.pendingApproval || row.status === "waiting-approval") {
          issue.value = "此会话正在等待确认，请停止生成或取消预览后从会话列表检查。";
          return;
        }
        timer = setTimeout(() => void poll(token, id), 1500);
        return;
      }
      const receipt = detail.events
        .slice()
        .reverse()
        .find((item) => item.kind === "tool" && item.payload?.receipt);
      charge.value = receipt?.content ?? "";
      if (row.status !== "completed")
        throw new Error(
          row.lastError || (row.status === "interrupted" ? "生成已停止" : "生成未完成"),
        );
      if (file.cursor) {
        if (!file.valid()) throw new Error("编辑缓冲区已变化，请重新请求建议");
        patch.value = parseNextPatch(file, editReply(detail));
        replacement.value = patch.value.replacement;
      } else replacement.value = replacementFrom(detail, file.text);
    } catch (error) {
      if (token === generation) report(error);
    }
  }
  async function generate() {
    if (busy.value || running.value || !instruction.value.trim() || replacement.value !== undefined)
      return;
    const token = ++generation;
    busy.value = true;
    issue.value = "";
    try {
      const input = editInput(file, instruction.value, receiver);
      await verify();
      if (token !== generation) return;
      const request = requests.prepare(workspace.key, input);
      const row = await api.createSession(workspace.id, {
        ...input,
        clientRequestId: request.clientRequestId,
      });
      if (token !== generation) return;
      checkEditSession(row, workspace.id, receiver);
      requests.clear(workspace.key, request.clientRequestId);
      session.value = row;
      publish(row);
      running.value = true;
      void poll(token, row.id);
    } catch (error) {
      if (token === generation) report(error);
    } finally {
      if (token === generation) busy.value = false;
    }
  }
  function resume() {
    if (!session.value || !running.value || busy.value) return;
    issue.value = "";
    clearTimeout(timer);
    void poll(++generation, session.value.id);
  }
  async function interrupt() {
    if (!running.value || busy.value || !session.value) return;
    const token = ++generation;
    clearTimeout(timer);
    busy.value = true;
    issue.value = "";
    try {
      await api.interruptSession(session.value.id);
      if (token === generation) void poll(token, session.value.id);
    } catch (error) {
      if (token === generation) report(error);
    } finally {
      if (token === generation) busy.value = false;
    }
  }
  function revise() {
    if (busy.value || running.value) return;
    patch.value = undefined;
    replacement.value = undefined;
    issue.value = "";
  }
  async function apply() {
    if (busy.value || running.value || replacement.value === undefined) return;
    const token = ++generation;
    busy.value = true;
    issue.value = "";
    try {
      await verify();
      if (token !== generation) return;
      const accepted = file.cursor
        ? patch.value && file.apply(replacement.value, patch.value)
        : file.apply(replacement.value);
      if (!accepted) throw new Error("编辑缓冲区已变化，请重新选取代码");
      applied();
    } catch (error) {
      if (token === generation) report(error);
    } finally {
      if (token === generation) busy.value = false;
    }
  }
  return {
    instruction,
    patch,
    busy,
    running,
    issue,
    charge,
    replacement,
    generate,
    resume,
    interrupt,
    revise,
    apply,
  };
}
