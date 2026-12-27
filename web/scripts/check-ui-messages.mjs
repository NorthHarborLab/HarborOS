import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { parse } from "vue/compiler-sfc";
import ts from "typescript";

const root = fileURLToPath(new URL("../../", import.meta.url));
const attributes = new Set([
  "title",
  "alt",
  "label",
  "aria-label",
  "placeholder",
  "confirm-text",
  "cancel-text",
]);
const notifications = new Set([
  "alert",
  "confirm",
  "prompt",
  "toast",
  "notify",
  "showError",
  "showMessage",
  "success",
  "warning",
  "error",
  "info",
]);

export function inspectMessages(file, source) {
  const hits = [];
  function record(line, kind, text) {
    if (/[\u4e00-\u9fff]/u.test(text))
      hits.push({ file, line, kind, text: text.trim().replace(/\s+/g, " ") });
  }
  function visitTemplate(node) {
    if (!node) return;
    if (node.type === 2) record(node.loc.start.line, "text", node.content);
    for (const prop of node.props ?? []) {
      if (prop.type === 6 && prop.value && attributes.has(prop.name))
        record(prop.loc.start.line, prop.name, prop.value.content);
    }
    for (const child of node.children ?? []) visitTemplate(child);
  }
  function visitScript(code, firstLine) {
    const tree = ts.createSourceFile(file, code, ts.ScriptTarget.Latest, false, ts.ScriptKind.TS);
    function visit(node) {
      if (ts.isCallExpression(node) && node.arguments.length) {
        const target = node.expression;
        const name = ts.isPropertyAccessExpression(target)
          ? target.name.text
          : target.getText(tree);
        const value = node.arguments[0];
        if (
          notifications.has(name) &&
          (ts.isStringLiteralLike(value) || ts.isTemplateExpression(value))
        ) {
          const line = tree.getLineAndCharacterOfPosition(value.getStart(tree)).line + firstLine;
          const text = ts.isTemplateExpression(value)
            ? [value.head.text, ...value.templateSpans.map((span) => span.literal.text)].join("{}")
            : value.text;
          record(line, name, text);
        }
      }
      ts.forEachChild(node, visit);
    }
    visit(tree);
  }
  if (file.endsWith(".vue")) {
    const { descriptor, errors } = parse(source, { filename: file });
    if (errors.length) throw Error(file + " " + errors.join("\n"));
    visitTemplate(descriptor.template?.ast);
    for (const script of [descriptor.script, descriptor.scriptSetup])
      if (script) visitScript(script.content, script.loc.start.line);
  } else visitScript(source, 1);
  return hits;
}

// 同一文件同类文案按出现次数比对, 避免移动行号掩盖新增或误报整份旧文件
export function addedMessages(previous, current) {
  const key = (entry) => JSON.stringify([entry.file, entry.kind, entry.text]);
  const counts = new Map();
  for (const entry of previous) counts.set(key(entry), (counts.get(key(entry)) ?? 0) + 1);
  return current.filter((entry) => {
    const n = counts.get(key(entry)) ?? 0;
    if (!n) return true;
    counts.set(key(entry), n - 1);
    return false;
  });
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const git = (...args) =>
    execFileSync("git", args, { cwd: root, encoding: "utf8", maxBuffer: 32 * 1024 * 1024 });
  const all = process.argv.includes("--all");
  const ref = process.argv.find((value) => value.startsWith("--base="))?.slice(7) ?? "HEAD";
  const commit = git("rev-parse", "--verify", "--end-of-options", ref + "^{commit}").trim();
  const files = (
    all
      ? git("ls-files", "-co", "--exclude-standard", "-z")
      : git("diff", "--name-only", "--diff-filter=ACMRT", "-z", commit) +
        "\0" +
        git("ls-files", "-o", "--exclude-standard", "-z")
  )
    .split("\0")
    .filter(
      (f) =>
        /^(?:apps\/(?:system\/)?[^/]+\/web\/src|web\/(?:apps|packages)\/[^/]+\/src)\/.*\.(?:vue|[jt]s)$/.test(
          f,
        ) && !/(?:\.(?:test|spec|d)\.ts$|\/__tests__\/)/.test(f),
    );
  const original = new Set(git("ls-tree", "-r", "--name-only", "-z", commit).split("\0"));
  const findings = [];
  for (const file of new Set(files)) {
    const current = inspectMessages(file, readFileSync(resolve(root, file), "utf8"));
    const previous =
      all || !original.has(file) ? [] : inspectMessages(file, git("show", commit + ":" + file));
    findings.push(...addedMessages(previous, current));
  }
  for (const { file, line, kind } of findings) console.error(file + ":" + line + " " + kind);
  console.log("检查文件 " + files.length + "，待处理中文文案 " + findings.length);
  if (findings.length) process.exitCode = 1;
}
