import { builtinModules } from "node:module";
import { execFileSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import { link, mkdir, mkdtemp, readFile, readdir, rm, writeFile } from "node:fs/promises";
import { dirname, extname, relative, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import ts from "typescript";
import { resolvePnpmCommand } from "./pnpm-command.mjs";

export const workspaceRoot = fileURLToPath(new URL("..", import.meta.url));
export const sdkRoot = resolve(workspaceRoot, "packages/module-sdk");

async function filesUnder(directory) {
  const files = [];
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    const path = resolve(directory, entry.name);
    if (entry.isDirectory()) files.push(...(await filesUnder(path)));
    else files.push(path);
  }
  return files.sort();
}

export function rewriteImports(source, filename, sourceRoot) {
  return source.replace(
    /(\bfrom\s+|\bimport\s*\(\s*|\bimport\s+)(["'])([^"']+)\2/g,
    (match, prefix, quote, specifier) => {
      let target;
      const internal = /^@desktop\/(sdk|contracts|ui|core)(?:\/(.*))?$/.exec(specifier);
      if (internal) target = resolve(sourceRoot, "internal", internal[1], internal[2] ?? "index");
      else if (specifier.startsWith(".")) target = resolve(dirname(filename), specifier);
      else return match;
      if (!extname(target)) {
        if (existsSync(`${target}.ts`)) target += ".ts";
        else if (existsSync(resolve(target, "index.ts"))) target = resolve(target, "index.ts");
        else throw new Error(`Unresolved SDK import ${specifier} in ${filename}`);
      }
      if (!existsSync(target)) throw new Error(`Missing SDK import ${specifier} in ${filename}`);
      const output = target.replace(/\.ts$/, ".js");
      let path = relative(dirname(filename), output).replaceAll("\\", "/");
      if (!path.startsWith(".")) path = `./${path}`;
      return `${prefix}${quote}${path}${quote}`;
    },
  );
}

export async function verifySdkArchiveInputs(directory = resolve(sdkRoot, "dist")) {
  const packageJson = JSON.parse(await readFile(resolve(sdkRoot, "package.json"), "utf8"));
  const external = new Set([
    ...Object.keys(packageJson.dependencies ?? {}),
    ...Object.keys(packageJson.peerDependencies ?? {}),
  ]);
  const files = await filesUnder(directory);
  for (const file of files) {
    if (!/\.(m?js|ts|vue|css)$/.test(file)) continue;
    const source = await readFile(file, "utf8");
    if (
      /@desktop\/|workspace:|packages\/(?:sdk|contracts|ui|core)\/src|web\/desktop\//.test(source)
    )
      throw new Error(`SDK contains repository-only references: ${relative(directory, file)}`);
    for (const match of source.matchAll(
      /(?:\bfrom\s+|\bimport\s*\(\s*|\bimport\s+)["']([^"']+)["']/g,
    )) {
      const specifier = match[1];
      if (specifier.startsWith(".")) {
        const target = resolve(dirname(file), specifier);
        if (!(target === directory || target.startsWith(`${directory}${sep}`)))
          throw new Error(`SDK import escapes package: ${specifier}`);
        if (!existsSync(target) && !existsSync(target.replace(/\.js$/, ".d.ts")))
          throw new Error(`SDK import missing from distribution: ${specifier} in ${file}`);
      } else {
        const name = specifier.startsWith("@")
          ? specifier.split("/").slice(0, 2).join("/")
          : specifier.split("/")[0];
        if (
          !external.has(name) &&
          !specifier.startsWith("node:") &&
          !builtinModules.includes(specifier)
        )
          throw new Error(`SDK undeclared external dependency: ${specifier}`);
      }
    }
  }
  return files.length;
}

export async function buildSdk({ pack = true } = {}) {
  const staging = resolve(workspaceRoot, ".artifacts/sdk-build");
  const sourceRoot = resolve(staging, "src");
  const distribution = resolve(sdkRoot, "dist");
  await rm(staging, { recursive: true, force: true });
  await rm(distribution, { recursive: true, force: true });
  for (const [name, directory] of [
    ["", resolve(sdkRoot, "src")],
    ...["sdk", "contracts", "ui", "core"].map((name) => [
      `internal/${name}`,
      resolve(workspaceRoot, "packages", name, "src"),
    ]),
  ]) {
    for (const file of await filesUnder(directory)) {
      if (/\.(test|spec)\.[^.]+$/.test(file) || !/\.(ts|mjs|vue|css|py)$/.test(file)) continue;
      const destination = resolve(sourceRoot, name, relative(directory, file));
      await mkdir(dirname(destination), { recursive: true });
      await writeFile(destination, await readFile(file));
    }
  }
  const inputs = await filesUnder(sourceRoot);
  for (const file of inputs) {
    const source = await readFile(file, "utf8");
    const rewritten = [".css", ".py"].includes(extname(file))
      ? source
      : rewriteImports(source, file, sourceRoot);
    await writeFile(file, rewritten);
    const destination = resolve(distribution, relative(sourceRoot, file).replace(/\.ts$/, ".js"));
    await mkdir(dirname(destination), { recursive: true });
    await writeFile(
      destination,
      extname(file) === ".ts"
        ? ts.transpileModule(rewritten, {
            compilerOptions: {
              target: ts.ScriptTarget.ES2022,
              module: ts.ModuleKind.ESNext,
              verbatimModuleSyntax: true,
            },
            fileName: file,
          }).outputText
        : rewritten,
    );
  }
  const config = {
    compilerOptions: {
      target: "ES2022",
      module: "ESNext",
      moduleResolution: "Bundler",
      strict: true,
      noUncheckedIndexedAccess: true,
      skipLibCheck: true,
      esModuleInterop: true,
      declaration: true,
      emitDeclarationOnly: true,
      declarationMap: false,
      rootDir: sourceRoot,
      outDir: distribution,
      types: [],
      lib: ["ES2022", "DOM", "DOM.Iterable"],
    },
    include: ["src/**/*.ts", "src/**/*.vue"],
  };
  await writeFile(resolve(staging, "tsconfig.json"), `${JSON.stringify(config, null, 2)}\n`);
  const pnpmCommand = resolvePnpmCommand();
  execFileSync(
    pnpmCommand[0],
    [...pnpmCommand.slice(1), "exec", "vue-tsc", "-p", resolve(staging, "tsconfig.json")],
    {
      cwd: workspaceRoot,
      stdio: "inherit",
    },
  );
  const files = await verifySdkArchiveInputs(distribution);
  const manifest = JSON.parse(readFileSync(resolve(sdkRoot, "package.json"), "utf8"));
  const archive = resolve(
    workspaceRoot,
    ".artifacts/sdk",
    `mistyberry-desktop-sdk-${manifest.version}.tgz`,
  );
  if (pack) {
    await mkdir(dirname(archive), { recursive: true });
    const stagingDir = await mkdtemp(resolve(dirname(archive), "pack-"));
    const candidate = resolve(stagingDir, "candidate.tgz");
    try {
      execFileSync(
        process.env.PYTHON ?? "python3",
        [resolve(workspaceRoot, "scripts/build-sdk-archive.py"), sdkRoot, candidate],
        { stdio: "inherit" },
      );
      try {
        await link(candidate, archive);
      } catch (error) {
        if (error.code !== "EEXIST") throw error;
        if (!(await readFile(archive)).equals(await readFile(candidate)))
          throw new Error("SDK " + manifest.version + " differs from the existing archive. Publish a new version.");
      }
    } finally {
      await rm(stagingDir, { recursive: true, force: true });
    }
  }
  console.log(
    `Built SDK ${manifest.version}: ${files} self-contained files${pack ? `, ${archive}` : ""}`,
  );
  return { files, archive, distribution };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url))
  await buildSdk();
