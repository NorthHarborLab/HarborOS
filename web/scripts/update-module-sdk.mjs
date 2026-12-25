import { access, copyFile, mkdir, readFile, writeFile } from "node:fs/promises";
import { constants } from "node:fs";
import { execFileSync } from "node:child_process";
import { basename, resolve } from "node:path";
import { discoverApplications, desktopRoot } from "./application-catalog.mjs";
import { resolvePnpmCommand } from "./pnpm-command.mjs";

const arguments_ = process.argv.slice(2);
if (arguments_.some((argument) => argument !== "--offline") || arguments_.length > 1)
  throw new Error("Usage: update-module-sdk.mjs [--offline]");
const offline = arguments_.includes("--offline");
async function writePackage(path, contents) {
  for (let attempt = 1; attempt <= 10; attempt += 1) {
    try {
      await writeFile(path, contents);
      return;
    } catch (error) {
      if (
        attempt === 10 ||
        !["EBUSY", "EPERM", "UNKNOWN"].includes(
          error && typeof error === "object" ? error.code : "",
        )
      )
        throw error;
      await new Promise((resolve_) => setTimeout(resolve_, attempt * 100));
    }
  }
}
const sdkPackage = JSON.parse(
  await readFile(resolve(desktopRoot, "packages/module-sdk/package.json"), "utf8"),
);
const archiveName = `harbor-desktop-sdk-${sdkPackage.version}.tgz`;
const archive = resolve(desktopRoot, ".artifacts/sdk", archiveName);

for (const application of discoverApplications()) {
  const vendor = resolve(application.directory, "vendor");
  const packagePath = resolve(application.directory, "package.json");
  const packageReference = `file:vendor/${archiveName}`;
  const pkg = JSON.parse(await readFile(packagePath, "utf8"));
  const lock = await readFile(resolve(application.directory, "pnpm-lock.yaml"), "utf8");
  const archivePath = resolve(vendor, archiveName);
  const archiveExists = await access(archivePath).then(
    () => true,
    () => false,
  );
  await mkdir(vendor, { recursive: true });
  if (archiveExists) {
    const [sourceBytes, existingBytes] = await Promise.all([
      readFile(archive),
      readFile(archivePath),
    ]);
    if (!sourceBytes.equals(existingBytes))
      throw new Error(`${application.path}: ${archiveName} already exists with different content`);
  } else await copyFile(archive, archivePath, constants.COPYFILE_EXCL);
  if (pkg.dependencies?.["@harbor/desktop-sdk"] === packageReference && lock.includes(archiveName))
    continue;
  if (!pkg.dependencies?.["@harbor/desktop-sdk"])
    throw new Error(`${application.path}: missing @harbor/desktop-sdk dependency`);
  pkg.dependencies["@harbor/desktop-sdk"] = packageReference;
  await writePackage(packagePath, `${JSON.stringify(pkg, null, 2)}\n`);
  const pnpmCommand = resolvePnpmCommand();
  execFileSync(
    pnpmCommand[0],
    [
      ...pnpmCommand.slice(1),
      "install",
      "--lockfile-only",
      "--no-frozen-lockfile",
      "--ignore-scripts",
      ...(offline ? ["--offline"] : []),
    ],
    { cwd: application.directory, stdio: "inherit" },
  );
}

console.log(`Updated ${discoverApplications().length} modules to ${basename(archive)}`);
