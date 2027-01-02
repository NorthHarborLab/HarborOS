import { mkdir, readFile, readdir, writeFile } from "node:fs/promises";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { build } from "vite";

const desktopRoot = fileURLToPath(new URL("..", import.meta.url));
const hashedAsset = /[-.][A-Za-z0-9_-]{8}\.(?:js|css|wasm|woff2?|ttf|png|jpe?g|gif|svg|ico|webp)$/;

export async function mergeShellAssets(source, destination) {
  let entries;
  try {
    entries = await readdir(source, { withFileTypes: true });
  } catch (error) {
    if (error.code === "ENOENT") return;
    throw error;
  }
  for (const entry of entries) {
    if (entry.isSymbolicLink()) throw new Error(`Shell asset must not be a symlink: ${entry.name}`);
    const input = resolve(source, entry.name);
    const output = resolve(destination, entry.name);
    if (entry.isDirectory()) {
      await mergeShellAssets(input, output);
      continue;
    }
    if (!entry.isFile() || !hashedAsset.test(entry.name)) continue;
    const content = await readFile(input);
    await mkdir(destination, { recursive: true });
    try {
      await writeFile(output, content, { flag: "wx" });
    } catch (error) {
      if (error.code !== "EEXIST") throw error;
      if (!content.equals(await readFile(output)))
        throw new Error(`Immutable Shell asset has conflicting content: ${entry.name}`);
    }
  }
}

export async function buildShell({
  root = desktopRoot,
  archive = resolve(root, ".artifacts/mistyberry-shell-assets"),
  runBuild = () => build({ configFile: resolve(root, "apps/shell/vite.config.ts") }),
} = {}) {
  const assets = resolve(root, "apps/shell/dist/assets");
  // Only retain chunks from successful builds of this protocol generation.
  // An existing dist may still contain assets from an incompatible installation.
  await runBuild();
  await mergeShellAssets(assets, archive);
  await mergeShellAssets(archive, assets);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url))
  await buildShell();
