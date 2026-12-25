import { spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { basename, resolve } from "node:path";
import { desktopRoot } from "./application-catalog.mjs";
import { resolvePnpmCommand } from "./pnpm-command.mjs";

// 每组只启动该测试文件实际使用的应用, 不启动整个模块目录
const appsBySpec = {
  "ai-chat-history.spec.ts": ["ai-playground"],
  "ai-management.spec.ts": ["ai-settings"],
  "avatar-editing.spec.ts": ["personal-center"],
  "builtins.spec.ts": [],
  "desktop.spec.ts": ["example"],
  "foundation-management.spec.ts": ["permission-management"],
  "host-services.spec.ts": ["host-services"],
  "host-ladder.spec.ts": ["host-ladder"],
  "host-logs.spec.ts": ["host-logs"],
  "local-data-sync.spec.ts": [],
  "local-files.spec.ts": ["local-files"],
  "minimize.spec.ts": ["example"],
  "notification-management.spec.ts": ["notification-channels"],
  "notification-channel-test.spec.ts": ["notification-channels"],
  "notifications.spec.ts": ["notification-center"],
  "packages.spec.ts": [],
  "permission-management.spec.ts": ["permission-management"],
  "personal-details.spec.ts": ["personal-center"],
  "personal-theme.spec.ts": ["personal-center"],
  "primary-buttons.spec.ts": ["permission-management"],
  "public-capabilities-lab.spec.ts": ["example"],
  "public-capabilities.spec.ts": [],
  "push-grid.spec.ts": ["permission-management"],
  "push.spec.ts": [],
  "quick-settings.spec.ts": [],
  "scheduled-task-management.spec.ts": ["task-management"],
  "secret-management.spec.ts": ["secret-management"],
  "server-task-center.spec.ts": [],
  "shared-menus.spec.ts": [],
  "storage-management.spec.ts": ["object-storage"],
  "storage-provider-secrets.spec.ts": ["object-storage"],
  "theme.spec.ts": ["personal-center", "notification-center", "example"],
  "user-management.spec.ts": ["user-management"],
  "ux-framework.spec.ts": ["object-storage"],
  "workspace.spec.ts": [],
  "widgets.spec.ts": ["host-monitor"],
};

const cli = resolve(desktopRoot, "node_modules/@playwright/test/cli.js");
const reportRoot = resolve(desktopRoot, ".artifacts/layout-serial");
const arguments_ = process.argv.slice(2);
if (arguments_.length === 1 && arguments_[0] === "--live") {
  const result = spawnSync(
    process.execPath,
    [resolve(desktopRoot, "scripts/check-layout-live.mjs")],
    {
      cwd: desktopRoot,
      stdio: "inherit",
    },
  );
  process.exit(result.status ?? 1);
}
if (arguments_.some((argument) => argument !== "--resume") || arguments_.length > 1)
  throw new Error("Usage: check-layout-serial.mjs [--resume | --live]");
const summaryPath = resolve(reportRoot, "summary.json");
const previous =
  arguments_.includes("--resume") && existsSync(summaryPath)
    ? JSON.parse(readFileSync(summaryPath, "utf8"))
    : [];
mkdirSync(reportRoot, { recursive: true });
const inventory = spawnSync(
  process.execPath,
  [cli, "test", "--list", "--grep", "layout", "--reporter=json"],
  { cwd: desktopRoot, encoding: "utf8", maxBuffer: 16 * 1024 * 1024 },
);
if (inventory.status !== 0) {
  process.stderr.write(inventory.stderr ?? "");
  process.exit(inventory.status ?? 1);
}
const discovered = JSON.parse(inventory.stdout);
const specs = new Map();
function collect(suite) {
  for (const spec of suite.specs ?? []) {
    const file = basename(spec.file ?? suite.file);
    specs.set(file, (specs.get(file) ?? 0) + spec.tests.length);
  }
  for (const child of suite.suites ?? []) collect(child);
}
for (const suite of discovered.suites ?? []) collect(suite);
if (!specs.size) throw new Error("No layout tests were discovered");
for (const spec of specs.keys())
  if (!Object.hasOwn(appsBySpec, spec))
    throw new Error(`Declare the applications needed by layout suite ${spec}`);

const results = [];
for (const [spec, expected] of specs) {
  const apps = appsBySpec[spec];
  const completed = previous.find(
    (entry) =>
      entry.spec === spec &&
      entry.passed &&
      entry.expected === expected &&
      JSON.stringify(entry.apps) === JSON.stringify(apps),
  );
  if (completed) {
    results.push(completed);
    continue;
  }
  const pnpmPrefix = resolvePnpmCommand().join(" ");
  const command = apps.length
    ? `${pnpmPrefix} dev:module ${apps.join(" ")} --shell`
    : `${pnpmPrefix} dev:shell`;
  const reportPath = resolve(reportRoot, `${spec}.json`);
  const filePattern = String.raw`(^|[/\\])${spec.replaceAll(".", "\\.")}$`;
  const result = spawnSync(
    process.execPath,
    [
      cli,
      "test",
      filePattern,
      "--grep",
      "layout",
      "--workers=1",
      "--reporter=line,json",
      "--output",
      resolve(reportRoot, spec),
    ],
    {
      cwd: desktopRoot,
      env: {
        ...process.env,
        HARBOR_TEST_WEB_SERVER_COMMAND: command,
        HARBOR_LAYOUT_APPS: JSON.stringify(apps),
        PLAYWRIGHT_JSON_OUTPUT_NAME: reportPath,
      },
      stdio: "inherit",
    },
  );
  let stats;
  try {
    stats = JSON.parse(readFileSync(reportPath, "utf8")).stats;
  } catch {
    stats = null;
  }
  const passed = result.status === 0 && stats?.expected === expected && stats?.skipped === 0;
  results.push({ spec, apps, expected, exitCode: result.status, passed, stats });
  writeFileSync(summaryPath, `${JSON.stringify(results, null, 2)}\n`);
  if (result.signal) break;
}
writeFileSync(summaryPath, `${JSON.stringify(results, null, 2)}\n`);
console.log(
  `Layout suites: ${results.filter((result) => result.passed).length}/${specs.size} passed`,
);
if (results.length !== specs.size || results.some((result) => !result.passed)) process.exitCode = 1;
