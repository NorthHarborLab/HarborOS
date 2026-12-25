import { readFile } from "node:fs/promises";
import { resolve } from "node:path";
import { parseSourceManifest } from "../packages/module-sdk/src/source-manifest.mjs";

const filename = process.argv[2];
if (!filename) throw new Error("Usage: read-desktop-package.mjs <desktop-package.jsonc>");
const path = resolve(filename);
console.log(JSON.stringify(parseSourceManifest(await readFile(path, "utf8"), path)));
