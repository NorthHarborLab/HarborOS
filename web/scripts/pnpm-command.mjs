import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import { dirname, resolve } from "node:path";

let cachedCommand;

export function resolvePnpmCommand() {
  if (cachedCommand) return cachedCommand;
  if (process.platform === "win32") {
    const corepackScript = resolve(
      dirname(process.execPath),
      "node_modules/corepack/dist/corepack.js",
    );
    cachedCommand = existsSync(corepackScript)
      ? [process.execPath, corepackScript, "pnpm"]
      : ["pnpm.cmd"];
    return cachedCommand;
  }
  const probe = spawnSync("corepack", ["--version"], { stdio: "ignore" });
  cachedCommand = probe.status === 0 ? ["corepack", "pnpm"] : ["pnpm"];
  return cachedCommand;
}
