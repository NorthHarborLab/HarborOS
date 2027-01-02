import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { discoverApplications } from "./application-catalog.mjs";

const scriptsDir = dirname(fileURLToPath(import.meta.url));
const webRoot = resolve(scriptsDir, "..");
const repoRoot = resolve(webRoot, "..");

const args = process.argv.slice(2);
const appId = args[0];
if (!appId || appId.startsWith("-")) {
  console.error("Usage: node scripts/pack-system-app.mjs <appId> [--version <ver>] [--out <dir>]");
  process.exit(1);
}

let versionOverride;
let outDir = resolve(repoRoot, ".runtime/data/package-repo");
for (let i = 1; i < args.length; i += 1) {
  if (args[i] === "--version" && args[i + 1]) {
    versionOverride = args[++i];
  } else if (args[i] === "--out" && args[i + 1]) {
    outDir = resolve(args[++i]);
  }
}

const app = discoverApplications().find((entry) => entry.manifest.id === appId);
if (!app) {
  console.error(`Unknown system app ID: ${appId}`);
  process.exit(1);
}

const manifestVersion = versionOverride ?? app.manifest.version;
const builtDir = resolve(webRoot, ".artifacts/system-packages", appId, app.manifest.version);
const distDir = existsSync(builtDir) ? builtDir : resolve(app.directory, "dist");
if (!existsSync(resolve(distDir, "index.html"))) {
  console.error(`Build output missing for ${appId}. Run node scripts/build-system-apps.mjs first.`);
  process.exit(1);
}

const packager = resolve(
  repoRoot,
  "sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager",
);
const privKey = resolve(repoRoot, ".runtime/data/system/local-publisher-private.pem");
const pubKey = resolve(repoRoot, ".runtime/data/system/local-publisher-public.pem");
if (!existsSync(packager) || !existsSync(privKey) || !existsSync(pubKey)) {
  console.error("Missing harbor-packager binary or local publisher signing keys.");
  process.exit(1);
}

const stageDir = mkdtempSync(resolve(tmpdir(), `harbor-syspkg-${appId}-`));
try {
  mkdirSync(resolve(stageDir, "web"), { recursive: true });
  cpSync(distDir, resolve(stageDir, "web"), { recursive: true });

  const pkgManifest = {
    schemaVersion: 1,
    id: app.manifest.id,
    name: app.manifest.name,
    description: app.manifest.description,
    version: manifestVersion,
    icon: app.manifest.icon,
    webEntry: app.manifest.entry ?? "index.html",
    defaultSize: app.manifest.defaultSize,
    minSize: app.manifest.minSize,
    capabilities: [],
    ...(app.manifest.widgets?.length ? { widgets: app.manifest.widgets } : {}),
    ...(app.manifest.fileHandlers?.length ? { fileHandlers: app.manifest.fileHandlers } : {}),
  };
  writeFileSync(resolve(stageDir, "manifest.json"), JSON.stringify(pkgManifest, null, 2));

  mkdirSync(outDir, { recursive: true });
  const targetPath = resolve(outDir, `${appId.replace(/^harbor-/, "mistyberry-")}-${manifestVersion}.mbpkg`);
  execFileSync(packager, ["pack", stageDir, targetPath, privKey, pubKey], { stdio: "inherit" });
  execFileSync(packager, ["verify", targetPath, pubKey], { stdio: "inherit" });
  console.log(`Ready in repo: ${targetPath}`);
} finally {
  rmSync(stageDir, { recursive: true, force: true });
}
