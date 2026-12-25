import { spawn } from "node:child_process";
import { existsSync } from "node:fs";
import { resolve } from "node:path";
import { discoverApplications, desktopRoot } from "./application-catalog.mjs";
import { selectApplications } from "./module-runner-options.mjs";
import { resolvePnpmCommand } from "./pnpm-command.mjs";

const [action, ...names] = process.argv.slice(2);
const allowed = [
  "install",
  "lint",
  "format",
  "format:check",
  "typecheck",
  "test",
  "build",
  "dev",
  "preview",
  "package",
];
if (!allowed.includes(action)) throw new Error(`Unknown module action: ${action}`);
const { applications, includeShell } = selectApplications(action, names, discoverApplications());
const children = new Set();
const pnpmCommand = resolvePnpmCommand();
function stop(signal) {
  for (const child of children) child.kill(signal);
}
process.on("SIGINT", () => stop("SIGINT"));
process.on("SIGTERM", () => stop("SIGTERM"));
function run(cwd, args) {
  return new Promise((resolve, reject) => {
    const child = spawn(pnpmCommand[0], [...pnpmCommand.slice(1), ...args], {
      cwd,
      stdio: "inherit",
    });
    children.add(child);
    child.on("error", reject);
    child.on("exit", (code, signal) => {
      children.delete(child);
      if (code === 0 || signal) resolve();
      else reject(new Error(`Module command failed (${code}): ${cwd}`));
    });
  });
}
async function ensureInstalled(application) {
  if (existsSync(resolve(application.directory, "node_modules/.modules.yaml"))) return;
  console.log(`Installing dependencies for ${application.name}`);
  await run(application.directory, ["install", "--frozen-lockfile"]);
}
try {
  const args = action === "install" ? ["install", "--frozen-lockfile"] : ["run", action];
  if (["dev", "preview"].includes(action)) {
    await Promise.all(applications.map(ensureInstalled));
    const tasks = applications.map((app) => run(app.directory, args));
    if (includeShell) tasks.push(run(desktopRoot, ["--filter", "@desktop/shell", action]));
    await Promise.all(tasks);
  } else for (const app of applications) await run(app.directory, args);
} catch (error) {
  stop("SIGTERM");
  console.error(error instanceof Error ? error.message : error);
  process.exitCode = 1;
}
