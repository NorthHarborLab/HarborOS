import { createHash } from "node:crypto";
import { realpathSync } from "node:fs";
import { readdir, readFile, mkdir, writeFile, rm, stat, cp, mkdtemp } from "node:fs/promises";
import { resolve, relative, basename, isAbsolute } from "node:path";
import { tmpdir } from "node:os";
import { fileURLToPath } from "node:url";
import { execFileSync } from "node:child_process";
import { desktopRoot, repositoryRoot, resolveApplication } from "./application-catalog.mjs";
import { checkModule } from "./check-module-boundaries.mjs";
import { resolvePnpmCommand } from "./pnpm-command.mjs";
import { parseSourceManifest } from "../packages/module-sdk/src/source-manifest.mjs";

const excluded = new Set([
  "node_modules",
  "dist",
  ".artifacts",
  ".git",
  "test-results",
  "playwright-report",
]);
async function hashes(directory, base = directory, ignoreGenerated = false) {
  const result = {};
  for (const entry of (await readdir(directory, { withFileTypes: true })).sort((a, b) =>
    a.name.localeCompare(b.name),
  )) {
    if (ignoreGenerated && excluded.has(entry.name)) continue;
    const path = resolve(directory, entry.name);
    if (entry.isSymbolicLink()) throw new Error(`Portable project contains a symlink: ${path}`);
    if (entry.isDirectory()) Object.assign(result, await hashes(path, base, ignoreGenerated));
    else
      result[relative(base, path)] = createHash("sha256")
        .update(await readFile(path))
        .digest("hex");
  }
  return result;
}

export async function verifyIndependentBuild(argv = []) {
  let name = "secret-management";
  if (argv.length) {
    if (argv.length !== 2 || argv[0] !== "--app")
      throw new Error("Usage: verify-independent-build.mjs [--app module-name]");
    name = argv[1];
  }
  const app = resolveApplication(name);
  const errors = checkModule(app);
  if (errors.length) throw new Error(errors.join("\n"));
  const shellDirectory = resolve(desktopRoot, "apps/shell/dist");
  if (!(await stat(resolve(shellDirectory, "index.html")).catch(() => undefined))?.isFile())
    throw new Error(
      "Build the Shell first; its existing output is required to verify it remains unchanged",
    );
  const shellBefore = await hashes(shellDirectory);
  const sourceBefore = await hashes(app.directory, app.directory, true);
  const temporaryRoot = await mkdtemp(
    resolve(realpathSync.native(tmpdir()), "mistyberry-independent-module-"),
  );
  const repositoryRelative = relative(repositoryRoot, temporaryRoot);
  if (!repositoryRelative.startsWith("..") && !isAbsolute(repositoryRelative))
    throw new Error("The temporary directory must be outside the repository");
  const project = resolve(temporaryRoot, app.name);
  const manifest = parseSourceManifest(
    await readFile(resolve(app.directory, "desktop-package.jsonc"), "utf8"),
    resolve(app.directory, "desktop-package.jsonc"),
  );
  const reportDirectory = resolve(desktopRoot, ".artifacts/independent-build", app.name);
  const archiveName = `${manifest.id}-${manifest.version}.zip`;
  try {
    await cp(app.directory, project, {
      recursive: true,
      filter: (path) => path === app.directory || !excluded.has(basename(path)),
    });
    if (JSON.stringify(sourceBefore) !== JSON.stringify(await hashes(project)))
      throw new Error(
        "The portable copy did not preserve all project sources, configuration, lockfile and vendored dependencies",
      );
    const environment = { ...process.env };
    for (const key of ["APP_OUT_DIR", "APP_VERSION", "NODE_PATH", "PNPM_WORKSPACE_DIR", "INIT_CWD"])
      delete environment[key];
    const commands = [
      ["install", "--frozen-lockfile"],
      ["run", "typecheck"],
      ["run", "build"],
      ["run", "package", "--output", `.artifacts/${archiveName}`],
    ];
    const pnpmCommand = resolvePnpmCommand();
    for (const command of commands)
      execFileSync(pnpmCommand[0], [...pnpmCommand.slice(1), ...command], {
        cwd: project,
        stdio: "inherit",
        env: environment,
      });
    if (!(await stat(resolve(project, "dist/index.html"))).isFile())
      throw new Error("The independent build did not create an entry page");
    const builtFiles = await hashes(resolve(project, "dist"));
    const forbidden = [
      repositoryRoot,
      "@desktop/",
      "web/desktop/packages/",
      "web/desktop/apps/shell/",
      "../../../../web/desktop/",
    ];
    for (const file of Object.keys(builtFiles)) {
      if (!/\.(js|mjs|css|html|map)$/.test(file)) continue;
      const content = await readFile(resolve(project, "dist", file), "utf8");
      if (
        forbidden.some((needle) => content.includes(needle)) ||
        /src\/services\/MistyBerry\.[^/]+\/management\/[^/]+\/src\//.test(content)
      )
        throw new Error(`Built output contains a repository or private source reference: ${file}`);
    }
    const archive = resolve(project, ".artifacts", archiveName);
    const archiveVerification = JSON.parse(
      execFileSync(
        process.env.PYTHON ?? "python3",
        [
          "-c",
          `
import json, pathlib, sys, zipfile
archive, expected_id, expected_version, repository = sys.argv[1:]
with zipfile.ZipFile(archive) as package:
    names = package.namelist()
    assert all(not name.startswith('/') and '..' not in pathlib.PurePosixPath(name).parts for name in names), 'Unsafe package entry'
    assert 'desktop-package.json' in names, 'Missing package manifest'
    manifest = json.loads(package.read('desktop-package.json'))
    assert manifest['id'] == expected_id and manifest['version'] == expected_version, 'Incorrect package identity'
    assert manifest['entry'] in names, 'Missing module entry'
    for name in names:
        if pathlib.PurePosixPath(name).suffix in ['.js', '.mjs', '.css', '.html', '.map']:
            content = package.read(name).decode('utf-8')
            assert not any(needle in content for needle in [repository, '@desktop/', 'web/desktop/packages/', 'web/desktop/apps/shell/', '/management/']), 'Private source reference in archive: ' + name
    print(json.dumps({'id': manifest['id'], 'version': manifest['version'], 'entry': manifest['entry'], 'files': len(names)}))
`,
          archive,
          manifest.id,
          manifest.version,
          repositoryRoot,
        ],
        { encoding: "utf8" },
      ),
    );
    const shellAfter = await hashes(shellDirectory);
    const sourceAfter = await hashes(app.directory, app.directory, true);
    if (JSON.stringify(shellBefore) !== JSON.stringify(shellAfter))
      throw new Error("Independent module build changed Shell artifacts");
    if (JSON.stringify(sourceBefore) !== JSON.stringify(sourceAfter))
      throw new Error("Independent module build changed the source project");
    await mkdir(reportDirectory, { recursive: true });
    await cp(archive, resolve(reportDirectory, archiveName));
    const report = {
      application: app.name,
      owner: app.owner,
      version: manifest.version,
      copiedOutsideRepository: true,
      installedWithFrozenLockfile: true,
      commands: commands.map((command) => [...pnpmCommand, ...command]),
      shellUnchanged: true,
      sourceProjectUnchanged: true,
      shellFiles: shellBefore,
      sourceFiles: sourceBefore,
      outputFiles: builtFiles,
      package: {
        ...archiveVerification,
        sha256: createHash("sha256")
          .update(await readFile(archive))
          .digest("hex"),
      },
    };
    await writeFile(
      resolve(reportDirectory, "report.json"),
      JSON.stringify(report, null, 2) + "\n",
    );
    console.log(
      `Verified ${app.name}: frozen install, typecheck, build and package outside the repository; ${Object.keys(shellBefore).length} Shell artifacts unchanged. Evidence: ${relative(desktopRoot, reportDirectory)}`,
    );
    return report;
  } finally {
    await rm(temporaryRoot, { recursive: true, force: true });
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  verifyIndependentBuild(process.argv.slice(2)).catch((error) => {
    console.error(error instanceof Error ? error.message : error);
    process.exitCode = 1;
  });
}
