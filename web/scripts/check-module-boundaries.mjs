import ts from "typescript";
import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import { resolve, relative, isAbsolute } from "node:path";
import { fileURLToPath } from "node:url";
import { discoverApplications } from "./application-catalog.mjs";

export function checkModule(app) {
  const errors = [];
  const pkg = JSON.parse(readFileSync(resolve(app.directory, "package.json"), "utf8"));
  const dependencies = { ...pkg.dependencies, ...pkg.devDependencies };
  const sdk = dependencies["@mistyberry/desktop-sdk"];
  if (!sdk) errors.push("missing versioned SDK dependency");
  for (const [name, value] of Object.entries(dependencies)) {
    if (name.startsWith("@desktop/") || /^(workspace:|link:)/.test(value))
      errors.push(`source dependency: ${name}`);
    if (value.startsWith("file:") && !/^file:vendor\/[^/]+\.tgz$/.test(value))
      errors.push(`nonportable dependency: ${name}`);
    if (
      /^file:vendor\/[^/]+\.tgz$/.test(value) &&
      !existsSync(resolve(app.directory, value.slice(5)))
    )
      errors.push(`missing portable dependency artifact: ${value.slice(5)}`);
  }
  const checkReference = (
    file,
    directory,
    specifier,
    requireTarget = false,
    allowDirectory = false,
  ) => {
    if (specifier.startsWith("@desktop/"))
      errors.push(`private framework import: ${file}: ${specifier}`);
    if (isAbsolute(specifier) || specifier.startsWith("file:") || /^[A-Za-z]:[\\/]/.test(specifier))
      errors.push(`absolute source reference: ${file}: ${specifier}`);
    if (specifier.startsWith(".")) {
      const resolved = resolve(directory, specifier.split(/[?#]/, 1)[0]);
      const target = relative(app.directory, resolved).replaceAll("\\", "/");
      if (target === ".." || target.startsWith("../") || isAbsolute(target))
        errors.push(`cross-project import: ${file}: ${specifier}`);
      else if (requireTarget) {
        const extensions = [
          ".ts",
          ".tsx",
          ".vue",
          ".js",
          ".jsx",
          ".mjs",
          ".cjs",
          ".mts",
          ".cts",
          ".json",
          ".css",
        ];
        const candidates = [
          resolved,
          ...extensions.map((extension) => `${resolved}${extension}`),
          ...extensions.map((extension) => resolve(resolved, `index${extension}`)),
        ];
        if (/\.js$/.test(resolved))
          candidates.push(resolved.slice(0, -3) + ".ts", resolved.slice(0, -3) + ".tsx");
        if (/\.mjs$/.test(resolved)) candidates.push(resolved.slice(0, -4) + ".mts");
        if (/\.cjs$/.test(resolved)) candidates.push(resolved.slice(0, -4) + ".cts");
        const exists = candidates.some((candidate) => {
          const entry = statSync(candidate, { throwIfNoEntry: false });
          return (
            entry?.isFile() || (allowDirectory && candidate === resolved && entry?.isDirectory())
          );
        });
        if (!exists) errors.push(`missing relative import: ${file}: ${specifier}`);
      }
    }
  };
  const visit = (directory) => {
    for (const entry of readdirSync(directory, { withFileTypes: true })) {
      if (["node_modules", "dist", ".artifacts", "vendor"].includes(entry.name)) continue;
      const file = resolve(directory, entry.name);
      if (entry.isSymbolicLink()) {
        errors.push(`source symlink: ${file}`);
        continue;
      }
      if (entry.isDirectory()) {
        visit(file);
        continue;
      }
      if (!/\.(tsx?|vue|jsx?|[mc][jt]s|css)$/.test(file)) continue;
      const source = readFileSync(file, "utf8");
      // 仅检查语法节点, 避免把测试数据与生成器中的源码字符串当成静态导入
      const scripts = file.endsWith(".vue")
        ? Array.from(source.matchAll(/<script\b[^>]*>([\s\S]*?)<\/script>/gi), (m) => m[1])
        : [];
      if (!scripts.length && !file.endsWith(".css")) scripts.push(source);
      for (const code of scripts) {
        const tree = ts.createSourceFile(
          file,
          code,
          ts.ScriptTarget.Latest,
          false,
          ts.ScriptKind.TS,
        );
        function inspect(node) {
          const url = ts.isNewExpression(node) && node.expression.getText(tree) === "URL";
          const call =
            ts.isCallExpression(node) &&
            ["import", "require"].includes(node.expression.getText(tree));
          const specifier =
            ts.isImportDeclaration(node) || ts.isExportDeclaration(node)
              ? node.moduleSpecifier
              : url || call
                ? node.arguments?.[0]
                : ts.isExternalModuleReference(node)
                  ? node.expression
                  : ts.isImportTypeNode(node) && ts.isLiteralTypeNode(node.argument)
                    ? node.argument.literal
                    : null;
          if (specifier && ts.isStringLiteralLike(specifier))
            checkReference(file, directory, specifier.text, true, url);
          ts.forEachChild(node, inspect);
        }
        inspect(tree);
      }
      for (const match of source.matchAll(/(?:@import\s*|\burl\s*\(\s*)["']([^"']+)["']/g))
        checkReference(file, directory, match[1], true);
      if (file.endsWith(".vue"))
        for (const match of source.matchAll(
          /<(?:style|script|template)\b[^>]*\bsrc=["']([^"']+)["']/gi,
        ))
          checkReference(file, directory, match[1], true);
    }
  };
  visit(app.directory);
  const configPath = resolve(app.directory, "tsconfig.json");
  if (existsSync(configPath)) {
    const config = JSON.parse(readFileSync(configPath, "utf8"));
    const compiler = config.compilerOptions ?? {};
    for (const value of [
      config.extends,
      compiler.baseUrl,
      ...(compiler.rootDirs ?? []),
      ...(compiler.typeRoots ?? []),
    ])
      if (typeof value === "string") checkReference(configPath, app.directory, value);
    const base = resolve(app.directory, compiler.baseUrl ?? ".");
    for (const values of Object.values(compiler.paths ?? {}))
      for (const value of values)
        checkReference(
          configPath,
          base,
          value.startsWith(".") || isAbsolute(value) ? value : `./${value}`,
        );
  }
  if (!existsSync(resolve(app.directory, "pnpm-lock.yaml")))
    errors.push("missing portable dependency artifact: pnpm-lock.yaml");
  return errors;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const applications = discoverApplications();
  const errors = applications.flatMap((app) =>
    checkModule(app).map((error) => `${app.name}: ${error}`),
  );
  if (errors.length) {
    console.error(errors.join("\n"));
    process.exitCode = 1;
  } else console.log(`Verified ${applications.length} independent module boundaries`);
}
