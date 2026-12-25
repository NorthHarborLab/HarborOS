import { existsSync, readdirSync, readFileSync } from "node:fs";
import { basename, resolve, relative } from "node:path";
import { fileURLToPath } from "node:url";
import { parseSourceManifest } from "../packages/module-sdk/src/source-manifest.mjs";

export const desktopRoot = fileURLToPath(new URL("..", import.meta.url));
export const repositoryRoot = resolve(desktopRoot, "..");

function moduleLocations(root) {
  return [
    { directory: resolve(root, "web/applications"), owner: "desktop" },
    { directory: resolve(root, "web/system-apps"), owner: "system" },
  ];
}

function readApplication(root, owner, directory) {
  const manifest = parseSourceManifest(
    readFileSync(resolve(directory, "desktop-package.jsonc"), "utf8"),
    resolve(directory, "desktop-package.jsonc"),
  );
  const pkg = JSON.parse(readFileSync(resolve(directory, "package.json"), "utf8"));
  return {
    name: basename(directory),
    owner,
    directory,
    path: relative(root, directory).replaceAll("\\", "/"),
    packageName: pkg.name,
    id: manifest.id,
  };
}

export function discoverApplications(root = repositoryRoot) {
  const locations = moduleLocations(root);
  const applications = [];
  for (const location of locations) {
    if (!existsSync(location.directory)) continue;
    for (const entry of readdirSync(location.directory, { withFileTypes: true })) {
      const directory = resolve(location.directory, entry.name);
      if (!entry.isDirectory() || !existsSync(resolve(directory, "desktop-package.jsonc")))
        continue;
      applications.push(readApplication(root, location.owner, directory));
    }
  }
  for (const field of ["name", "id", "packageName"]) {
    const seen = new Set();
    for (const application of applications) {
      if (!application[field] || seen.has(application[field]))
        throw new Error(`Duplicate or missing module ${field}: ${application[field]}`);
      seen.add(application[field]);
    }
  }
  return applications.sort((a, b) => a.name.localeCompare(b.name));
}

export function resolveApplication(name, root = repositoryRoot) {
  if (!name || typeof name !== "string" || name.includes("/") || name.includes("\\"))
    throw new Error(`Unknown module: ${name}`);
  const matches = [];
  for (const location of moduleLocations(root)) {
    const directory = resolve(location.directory, name);
    if (existsSync(resolve(directory, "desktop-package.jsonc")))
      matches.push(readApplication(root, location.owner, directory));
  }
  if (!matches.length) throw new Error(`Unknown module: ${name}`);
  if (matches.length > 1) throw new Error(`Duplicate or missing module name: ${name}`);
  return matches[0];
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const applications = discoverApplications();
  console.log(
    process.argv.includes("--names")
      ? applications.map((item) => item.name).join("\n")
      : JSON.stringify(applications, null, 2),
  );
}
