import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { resolveApplication } from "./application-catalog.mjs";
import { resolvePnpmCommand } from "./pnpm-command.mjs";
import { parseSourceManifest } from "../packages/module-sdk/src/source-manifest.mjs";

export const limits = Object.freeze({
  compressedBytes: 20 * 1024 * 1024,
  expandedBytes: 64 * 1024 * 1024,
  files: 2_000,
  assetBytes: 8 * 1024 * 1024,
  manifestBytes: 64 * 1024,
});

const root = fileURLToPath(new URL("..", import.meta.url));

export { validateManifest } from "../packages/module-sdk/src/manifest.mjs";

function argumentsOf(argv) {
  const result = { application: "", version: "", output: "" };
  const values = [...argv];
  result.application = values.shift() ?? "";
  while (values.length) {
    const flag = values.shift();
    const value = values.shift();
    if (!value || !["--version", "--output"].includes(flag))
      throw new Error(`未知或不完整的参数 ${flag ?? ""}`);
    if (flag === "--version") result.version = value;
    else result.output = value;
  }
  return result;
}

export async function packageApplication(argv, options = {}) {
  const args = argumentsOf(argv);
  const application = resolveApplication(args.application);
  const manifest = parseSourceManifest(
    readFileSync(resolve(application.directory, "desktop-package.jsonc"), "utf8"),
    resolve(application.directory, "desktop-package.jsonc"),
  );
  const execute = options.execute ?? execFileSync;
  const flags = [];
  if (args.version) flags.push("--version", args.version);
  flags.push(
    "--output",
    resolve(
      root,
      args.output || `.artifacts/packages/${manifest.id}-${args.version || manifest.version}.zip`,
    ),
  );
  const pnpmCommand = resolvePnpmCommand();
  execute(pnpmCommand[0], [...pnpmCommand.slice(1), "run", "package", ...flags], {
    cwd: application.directory,
    stdio: "inherit",
  });
}

const invoked = process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (invoked)
  packageApplication(process.argv.slice(2)).catch((error) => {
    console.error(error instanceof Error ? error.message : error);
    process.exitCode = 1;
  });
