import { globSync, readFileSync } from "node:fs";
import { basename, dirname, resolve } from "node:path";
import { checkDesktopSdk, sdkIntegrity } from "./desktop-sdk-lock.mjs";
import { checkModule } from "./check-module-boundaries.mjs";
const source = readFileSync("kernel/MistyBerry.Kernel/Core/SystemPackageWhitelist.cs", "utf8");
const body = source.match(/ProtectedIds\s*=\s*new\([^)]*\)\s*\{([^}]*)\}/)?.[1];
if (!body) throw Error("无法读取系统包白名单");
const expected = new Set(Array.from(body.matchAll(/"([^"]+)"/g), (m) => m[1]));
const seen = new Set();
const errors = [];
const version = JSON.parse(readFileSync("web/packages/module-sdk/package.json", "utf8")).version;
const lock = JSON.parse(readFileSync("web/desktop-sdk.lock.json", "utf8"));
const consumers = new Set(Object.keys(lock.applications));
const archive = "mistyberry-desktop-sdk-" + version + ".tgz";
const sdk = readFileSync(".artifacts/sdk/npm/" + archive);

if (sdkIntegrity(sdk) !== lock.archives[version])
  errors.push(archive + " 导出内容与发布记录不一致");

function checkApplication(root, id) {
  const manifest = JSON.parse(readFileSync(resolve(root, "manifest.json"), "utf8"));
  if (manifest.headless === true || manifest.backend?.headless === true) {
    if (!manifest.backend?.entrypoint) errors.push(id + " 缺少后端入口");
    if (!manifest.webEntry) return;
  }
  const directory = resolve(root, "web");
  const pkg = JSON.parse(readFileSync(resolve(directory, "package.json"), "utf8"));
  const dependency =
    pkg.dependencies?.["@mistyberry/desktop-sdk"] ?? pkg.devDependencies?.["@mistyberry/desktop-sdk"];
  consumers.delete(id);
  const error = checkDesktopSdk(lock, id, directory, dependency);
  if (error) errors.push(id + " " + error);
  for (const message of checkModule({ directory })) errors.push(id + " " + message);
}
for (const path of globSync("apps/system/*/manifest.json").sort()) {
  const { id } = JSON.parse(readFileSync(path, "utf8"));
  const root = dirname(path);
  if (seen.has(id) || !expected.has(id) || id !== basename(root)) errors.push(path);
  seen.add(id);
  checkApplication(root, id);
}
for (const id of expected) if (!seen.has(id)) errors.push("缺失 " + id);
const other = new Set([
  "mistyberry-agent",
  "mistyberry-apiman",
  "mistyberry-board",
  "mistyberry-browser",
  "mistyberry-code",
  "mistyberry-db",
  "mistyberry-devkit",
  "mistyberry-docker",
  "mistyberry-ladder",
  "mistyberry-mind",
  "mistyberry-photos",
]);
for (const path of globSync("apps/*/manifest.json")) {
  const { id } = JSON.parse(readFileSync(path, "utf8"));
  const root = dirname(path);
  if (!other.delete(id) || id !== basename(root)) errors.push(path);
  checkApplication(root, id);
}
for (const id of other) errors.push("缺失 " + id);
for (const id of consumers) errors.push(id + " 桌面 SDK 锁记录没有对应的前端");
console.log({ expected: expected.size, actual: seen.size, errors });
if (!expected.size || errors.length) process.exitCode = 1;
