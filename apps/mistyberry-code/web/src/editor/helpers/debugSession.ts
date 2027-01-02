import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import { debugLanguage } from "./debugLanguages";
import type { DebugSources } from "./debugSources";
import { printable, quote, type Launch } from "./runProfiles";

export type DebugReader = Pick<ReturnType<typeof createDesktopClient>["devEditor"], "readFile">;
export type DebugEngine = NonNullable<ReturnType<typeof debugLanguage>>;
export type DebugLaunch = {
  purpose: "debug";
  root: string;
  line: string;
  path: string;
  etag: string;
  port?: never;
} & (
  | { engine: "gdb"; executable: { path: string; etag: string } }
  | { engine: "pdb" | "node"; executable?: never }
);
export type TerminalLaunch = Launch | DebugLaunch;

export function debugSource(sources: DebugSources | undefined, root: string, path: string) {
  if (sources?.root === root) return sources.files.find((file) => file.path === path);
}

function verifyEditor(sources: DebugSources | undefined, root: string, path: string, etag: string) {
  if (!sources) return;
  if (sources.root !== root) throw Error("工作区已切换，请重新预览");
  const source = debugSource(sources, root, path);
  if (source && (source.dirty || source.etag !== etag))
    throw Error("编辑器与调试入口版本不符，请保存或重新加载后重新预览");
}

function requireRelativeFile(path: string) {
  if (
    !printable(path) ||
    path.includes("\\") ||
    path.trim() !== path ||
    path.split("/").some((part) => !part || part === "." || part === ".." || part === ".git")
  )
    throw Error("请使用工作区内的相对路径，移除控制字符和特殊目录");
}

export function debugEngine(path: string): DebugEngine {
  requireRelativeFile(path);
  const engine = debugLanguage(path);
  if (!engine) throw Error("请选择 Python、JavaScript、可擦除类型的 TypeScript 或 C/C++ 源文件");
  return engine;
}

export const debugRuntimes: Record<DebugEngine, string> = {
  pdb: "/usr/bin/python3",
  node: "/usr/bin/node",
  gdb: "/usr/bin/gdb",
};

// 只加载本地符号。初始化命令在读入可执行文件之前生效，启动被调程序需要单独确认。
const gdbScript = [
  'program="$1/$4"',
  'test -f "$program" && test -x "$program" && test "$(/usr/bin/realpath -e -- "$program")" = "$program" || { echo "程序路径已变化、含符号链接或不可执行"; exit 1; }',
  'export DEBUGINFOD_URLS=""',
  'exec "$3" --nx --quiet --nw -iex "set auto-load off" -iex "set debuginfod enabled off" -iex "set startup-with-shell off" -iex "set pagination off" -iex "set style enabled off" -iex "set breakpoint pending off" --se="$program"',
].join("; ");

export async function previewDebug(
  reader: DebugReader,
  root: string,
  path: string,
  runtime: string,
  sources?: DebugSources,
  program = "",
): Promise<DebugLaunch> {
  const engine = debugEngine(path);
  if (!root.startsWith("/") || !printable(root)) throw Error("工作区路径无效");
  if (engine === "gdb") {
    requireRelativeFile(program);
    if (path === program) throw Error("请选择与源文件对应的已编译程序");
  }
  const binary = runtime || debugRuntimes[engine];
  if (!binary.startsWith("/") || !printable(binary))
    throw Error("解释器或调试器需要 Linux 绝对路径");
  // 固定脚本和位置参数分开。先替换登录 Shell，失败也不退回可交互的命令行。
  const script = [
    "set -e",
    'cd -P "$1"',
    'file="$1/$2"',
    'test -f "$file" && test "$(/usr/bin/realpath -e -- "$file")" = "$file" || { echo "入口路径已变化或含符号链接"; exit 1; }',
    engine === "gdb"
      ? gdbScript
      : engine === "node"
        ? 'unset NODE_OPTIONS NODE_PATH NODE_INSPECT_RESUME_ON_START; exec "$3" inspect --port=0 "$file"'
        : 'exec "$3" -I -m pdb "$file"',
  ].join("; ");
  const line = [
    "exec /bin/sh -c",
    quote(script),
    "debug",
    quote(root),
    quote(path),
    quote(binary),
    ...(engine === "gdb" ? [quote(program)] : []),
  ].join(" ");
  if (new TextEncoder().encode(line).length > 3000)
    throw Error("终端输入超过 3000 字节，请缩短路径");
  const { etag } = await readVersion(reader, root, path);
  verifyEditor(sources, root, path, etag);
  if (engine === "gdb") {
    const executable = await readVersion(reader, root, program, true);
    return {
      purpose: "debug",
      root,
      engine,
      line,
      path,
      etag,
      executable: { path: program, etag: executable.etag },
    };
  }
  return { purpose: "debug", root, engine, line, path, etag };
}

async function readVersion(reader: DebugReader, root: string, path: string, binary = false) {
  const file = await reader.readFile(root, path);
  if (
    !file.etag ||
    file.rootPath !== root ||
    file.relativePath !== path ||
    file.isBinary !== binary ||
    file.isTooLarge
  )
    throw Error(
      binary
        ? "请选择当前工作区中可读取且不超过 4 MiB 的二进制程序"
        : "请确认入口是当前工作区可读取的文本文件",
    );
  return file;
}

export async function verifyDebug(
  reader: DebugReader,
  root: string,
  launch: DebugLaunch,
  sources?: DebugSources,
) {
  if (launch.root !== root) throw Error("调试工作区已变化，请重新预览");
  verifyEditor(sources, root, launch.path, launch.etag);
  const file = await readVersion(reader, root, launch.path);
  if (file.etag !== launch.etag) throw Error("入口文件已变化，请关闭终端后重新预览");
  if (launch.engine === "gdb") {
    const program = await readVersion(reader, root, launch.executable.path, true);
    if (program.etag !== launch.executable.etag)
      throw Error("可执行文件已变化，请关闭终端后重新预览");
  }
  return file;
}

export interface MarkerRequest {
  action: "apply" | "clear";
  line: number;
}

// 标记始终指向启动时的入口文件。单独使用行号会在单步进入依赖后操作错误的文件。
export async function markerCommand(
  reader: DebugReader,
  root: string,
  launch: DebugLaunch,
  sources: DebugSources | undefined,
  request: MarkerRequest,
  sent: ReadonlySet<number>,
) {
  const { line, action } = request;
  const { engine, path } = launch;
  if (
    !Number.isSafeInteger(line) ||
    line < 1 ||
    line > 9999999 ||
    !root.startsWith("/") ||
    !printable(root) ||
    debugEngine(path) !== engine
  )
    throw Error("入口路径或断点行号无效");
  if (
    action === "apply"
      ? !debugSource(sources, root, path)?.lines.includes(line)
      : action !== "clear" || !sent.has(line)
  )
    throw Error("断点标记已变化，请重新选择");
  const file = root + "/" + path;
  let command: string;
  if (engine === "pdb") {
    // pdb 以逗号分隔条件，以双分号排队后续命令，不能通过 Shell 引号转义。
    if (file.includes(",") || file.includes(";;"))
      throw Error("pdb 不支持此路径的断点快捷操作，请在入口暂停时手动指定行号");
    command = (action === "apply" ? "break " : "clear ") + file + ":" + line;
  } else if (engine === "gdb") {
    // GDB 的 linespec 不是 Shell 命令。含单引号时只允许没有条件、线程等歧义的简单路径。
    if (
      file.includes("\\") ||
      file.includes('"') ||
      (file.includes("'") &&
        (!/^[/\p{L}\p{N}_ .+'-]+$/u.test(file) ||
          /\s(?:if|thread|task|inferior|-[a-z])\b/iu.test(file)))
    )
      throw Error("GDB 无法安全定位此路径，请在源码暂停时手动指定行号");
    const location = file.includes("'") ? file : "'" + file + "'";
    command = (action === "apply" ? "break " : "clear ") + location + ":" + line;
  } else {
    // Inspector 匹配 Node 的 POSIX 文件 URL，不能把原始文件名拼入 JavaScript 表达式。
    const url =
      "file://" +
      encodeURI(file).replaceAll("#", "%23").replaceAll("?", "%3F").replaceAll("~", "%7E");
    command = (action === "apply" ? "sb(" : "cb(") + JSON.stringify(url) + "," + line + ")";
  }
  if (new TextEncoder().encode(command).length > 3000)
    throw Error("断点路径过长，请使用手动调试命令");
  const source = await verifyDebug(reader, root, launch, sources);
  if (line > source.content.split(/\r\n?|\n/u).length) throw Error("行号超出入口文件范围");
  return command;
}

export const debugActions = [
  { label: "继续", pdb: "continue", node: "cont", gdb: "continue" },
  { label: "逐行", pdb: "next", node: "next", gdb: "next" },
  { label: "进入", pdb: "step", node: "step", gdb: "step" },
  { label: "跳出", pdb: "return", node: "out", gdb: "finish" },
  { label: "调用栈", pdb: "where", node: "bt", gdb: "backtrace" },
  { label: "断点列表", pdb: "break", node: "breakpoints", gdb: "info breakpoints" },
  { label: "退出", pdb: "quit", node: ".exit", gdb: "quit" },
] as const;

export function breakpoint(engine: DebugEngine, line: string) {
  if (!/^[1-9][0-9]{0,6}$/u.test(line)) return "";
  return engine === "node" ? "sb(" + line + ")" : "break " + line;
}
export function inspectName(engine: DebugEngine, name: string) {
  if (
    !(
      engine === "node" ? /^[\p{L}_$][\p{L}\p{N}_$]{0,99}$/u : /^[\p{L}_][\p{L}\p{N}_]{0,99}$/u
    ).test(name)
  )
    return "";
  return (engine === "gdb" ? "print " : "p ") + name;
}
