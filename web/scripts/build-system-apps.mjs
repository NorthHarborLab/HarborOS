import { existsSync, readFileSync } from "node:fs";
import { cp, mkdir, rm, writeFile } from "node:fs/promises";
import { resolve } from "node:path";
import { spawn } from "node:child_process";
import { discoverApplications, desktopRoot } from "./application-catalog.mjs";
import { parseSourceManifest } from "../packages/module-sdk/src/source-manifest.mjs";
import { resolvePnpmCommand } from "./pnpm-command.mjs";

const pnpmCommand = resolvePnpmCommand();
const outRoot = resolve(desktopRoot, ".artifacts/system-packages");
const concurrency = Math.max(1, Number(process.env.MISTYBERRY_BUILD_CONCURRENCY ?? 4));
const skipExample = !process.argv.includes("--include-example");

function run(cwd, args) {
  return new Promise((resolvePromise, rejectPromise) => {
    const child = spawn(pnpmCommand[0], [...pnpmCommand.slice(1), ...args], {
      cwd,
      stdio: ["ignore", "pipe", "pipe"],
      env: { ...process.env, COREPACK_ENABLE_DOWNLOAD_PROMPT: "0" },
    });
    let output = "";
    child.stdout.on("data", (chunk) => {
      output += chunk.toString();
    });
    child.stderr.on("data", (chunk) => {
      output += chunk.toString();
    });
    child.on("error", rejectPromise);
    child.on("exit", (code) => {
      if (code === 0) resolvePromise();
      else
        rejectPromise(
          new Error(`Command failed (${code}) in ${cwd}: pnpm ${args.join(" ")}\n${output}`),
        );
    });
  });
}

async function buildOne(app) {
  const manifestPath = resolve(app.directory, "desktop-package.jsonc");
  const manifest = parseSourceManifest(readFileSync(manifestPath, "utf8"), manifestPath);
  const pkgJson = JSON.parse(readFileSync(resolve(app.directory, "package.json"), "utf8"));
  const expectedSdk = pkgJson.dependencies?.["@mistyberry/desktop-sdk"] ?? "";
  const installedSdkPkg = resolve(app.directory, "node_modules/@mistyberry/desktop-sdk/package.json");
  let needsInstall = !existsSync(resolve(app.directory, "node_modules/.modules.yaml"));
  if (!needsInstall && existsSync(installedSdkPkg)) {
    const currentVer = JSON.parse(readFileSync(installedSdkPkg, "utf8")).version;
    if (expectedSdk && !expectedSdk.includes(currentVer)) needsInstall = true;
  }
  if (needsInstall) {
    await run(app.directory, [
      "install",
      "--frozen-lockfile",
      "--prefer-offline",
      "--ignore-scripts",
    ]);
  }
  await run(app.directory, ["run", "build"]);
  const distDir = resolve(app.directory, "dist");
  const targetDir = resolve(outRoot, manifest.id, manifest.version);
  await rm(targetDir, { recursive: true, force: true });
  await mkdir(targetDir, { recursive: true });
  await cp(distDir, targetDir, { recursive: true });
  await writeFile(
    resolve(targetDir, "desktop-package.json"),
    `${JSON.stringify(manifest, null, 2)}\n`,
  );
  console.log(`Built system app ${manifest.id}@${manifest.version}`);
}

const apps = discoverApplications().filter((app) => !(skipExample && app.name === "example"));
await rm(outRoot, { recursive: true, force: true });
await mkdir(outRoot, { recursive: true });

let index = 0;
const workers = Array.from({ length: Math.min(concurrency, apps.length) }, async () => {
  while (index < apps.length) {
    const current = apps[index++];
    if (!current) break;
    await buildOne(current);
  }
});
await Promise.all(workers);
console.log(`Built all ${apps.length} system Vue apps into ${outRoot}`);
