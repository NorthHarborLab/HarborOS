import type { CodeRunApi } from "../components/ServicesDebugDock.vue";
import { t } from "./ideActionsAndAi";
import { resolveWebSocketUrl } from "./lspClient";

// RunTargetService.SplitArgs 解析双引号和反斜线, Vitest 再将 -t 参数作为正则表达式。
function quoteArgument(value: string) {
  return '"' + value.replace(/["\\]/g, "\\$&") + '"';
}

export function vitestPattern(name: string, isParameterized = false) {
  const pattern = isParameterized
    ? name.replace(/%%|%[sidfojp#]|\$[A-Za-z_][\w.]*|[.*+?^${}()|[\]\\]/gu, (part) =>
        part.length > 1 ? ".*" : "\\" + part,
      )
    : name.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
  return "^" + pattern + "$";
}

const ansiSequence = new RegExp(String.fromCharCode(27) + "\\[[0-?]*[ -/]*[@-~]", "gu");

function noMatches(output: string) {
  const plain = output.replace(ansiSequence, "");
  if (!plain.trim()) return true;
  // A passing file count is not a passing test count.
  const summary = plain.replace(/^\s*Test Files\b.*$/gimu, "");
  const hasPassingTests = /\b[1-9]\d*\s+pass(?:ed|ing)\b|\bpass\s+[1-9]\d*\b/iu.test(summary);
  return (
    /\b0\s+passed\b|\bno tests? found\b|\b0 tests?\b/iu.test(summary) ||
    (/\b\d+\s+(?:skipped|todo)\b/iu.test(summary) && !hasPassingTests)
  );
}

interface JavaScriptTestResult {
  succeeded: boolean;
  exitCode: number;
  reason?: "no-tests-matched";
}

export async function runJavaScriptTest(
  api: CodeRunApi,
  rootPath: string,
  relativePath: string,
  name: string,
  signal: AbortSignal,
  isParameterized = false,
): Promise<JavaScriptTestResult> {
  const { items } = await api.listTargets(rootPath);
  signal.throwIfAborted();
  // 在多包仓库中只运行包含当前文件的最近一层 test 脚本。
  const target = items
    .filter((item) => item.kind === "npm-script" && item.scriptName === "test")
    .map((item) => ({
      item,
      prefix:
        item.cwdRelativePath && item.cwdRelativePath !== "." ? item.cwdRelativePath + "/" : "",
    }))
    .filter(({ prefix }) => relativePath.startsWith(prefix))
    .sort((a, b) => b.prefix.length - a.prefix.length)[0];
  if (!target) {
    throw new Error(t("未找到适用的 npm test 脚本", "No matching npm test script found"));
  }
  const pattern = vitestPattern(name, isParameterized);
  const file = "./" + relativePath.slice(target.prefix.length);
  const stream = await api.openRunStream({
    rootPath,
    targetId: target.item.id,
    extraArgs: `-- -t ${quoteArgument(pattern)} ${quoteArgument(file)}`,
  });
  if (signal.aborted && "close" in stream) stream.close();
  signal.throwIfAborted();
  const socket = "wsUrl" in stream ? new WebSocket(resolveWebSocketUrl(stream.wsUrl)) : stream;

  let cancel: () => void;
  let output = "";
  return new Promise<JavaScriptTestResult>((resolve, reject) => {
    const disconnected = () => reject(new Error(t("运行流已断开", "Run stream disconnected")));
    cancel = () => reject(signal.reason);
    signal.addEventListener("abort", cancel, { once: true });
    socket.onclose = disconnected;
    socket.onerror = disconnected;
    socket.onmessage = ({ data }) => {
      if (typeof data !== "string") return;
      let frame;
      try {
        frame = JSON.parse(data);
      } catch {
        return;
      }
      if (frame?.type === "exit") {
        const exitCode = frame.exitCode;
        if (typeof exitCode !== "number") disconnected();
        else if (exitCode === 0 && noMatches(output)) {
          resolve({ succeeded: false, exitCode, reason: "no-tests-matched" });
        } else resolve({ succeeded: exitCode === 0, exitCode });
      } else if (frame?.type === "error") {
        reject(new Error(frame.message || t("启动失败", "Launch failed")));
      } else if (typeof frame?.data === "string") {
        // Keep the final summary even when the runner splits it across frames.
        output = (output + frame.data).slice(-65536);
      }
    };
    if (socket.readyState >= 2) disconnected();
  }).finally(() => {
    signal.removeEventListener("abort", cancel);
    socket.onmessage = socket.onerror = socket.onclose = null;
    socket.close();
  });
}
