#!/usr/bin/env node
import { execFileSync, spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import { readFile, mkdir, rm, writeFile, stat } from "node:fs/promises";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { isPackageIconAsset, validateManifest } from "./manifest.mjs";
import { parseSourceManifest } from "./source-manifest.mjs";

const args = process.argv.slice(2);
let version, output;
for (let index = 0; index < args.length; index += 2) {
  const flag = args[index],
    value = args[index + 1];
  if (!value || !["--version", "--output"].includes(flag))
    throw new Error(`Invalid argument: ${flag}`);
  if (flag === "--version") version = value;
  else output = value;
}
const root = process.cwd();
const source = parseSourceManifest(await readFile(resolve(root, "desktop-package.jsonc"), "utf8"));
const pkg = JSON.parse(await readFile(resolve(root, "package.json"), "utf8"));
if (!version && pkg.version !== source.version)
  throw new Error("package.json and desktop-package.jsonc versions must match");
const manifest = validateManifest({ ...source, version: version ?? source.version });
const buildDir = resolve(root, ".artifacts/package-build", manifest.version);
const manifestPath = resolve(buildDir, "../", `${manifest.version}.desktop-package.json`);
const archive = resolve(
  root,
  output ?? `.artifacts/packages/${manifest.id}-${manifest.version}.zip`,
);
await rm(buildDir, { recursive: true, force: true });
await mkdir(buildDir, { recursive: true });
const pnpmCommand = (() => {
  if (process.platform === "win32") {
    const corepackScript = resolve(
      dirname(process.execPath),
      "node_modules/corepack/dist/corepack.js",
    );
    return existsSync(corepackScript) ? [process.execPath, corepackScript, "pnpm"] : ["pnpm.cmd"];
  }
  return spawnSync("corepack", ["--version"], { stdio: "ignore" }).status === 0
    ? ["corepack", "pnpm"]
    : ["pnpm"];
})();
execFileSync(pnpmCommand[0], [...pnpmCommand.slice(1), "run", "build"], {
  cwd: root,
  stdio: "inherit",
  env: { ...process.env, APP_VERSION: manifest.version, APP_OUT_DIR: buildDir },
});
if (!(await stat(resolve(buildDir, manifest.entry))).isFile())
  throw new Error("Module entry is missing");
if (isPackageIconAsset(manifest.icon)) {
  const iconStat = await stat(resolve(buildDir, manifest.icon)).catch(() => undefined);
  if (!iconStat?.isFile()) throw new Error("Module icon asset is missing");
}
await writeFile(manifestPath, JSON.stringify(manifest, null, 2) + "\n");
const limits = {
  compressedBytes: 20 * 1024 * 1024,
  expandedBytes: 64 * 1024 * 1024,
  files: 2000,
  assetBytes: 8 * 1024 * 1024,
  manifestBytes: 64 * 1024,
};
execFileSync(
  process.env.PYTHON ?? "python3",
  [
    fileURLToPath(new URL("./tools/package-app.py", import.meta.url)),
    manifestPath,
    buildDir,
    archive,
    JSON.stringify(limits),
  ],
  { cwd: root, stdio: "inherit" },
);
console.log(`Created ${archive}`);
