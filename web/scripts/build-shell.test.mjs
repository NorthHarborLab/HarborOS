import assert from "node:assert/strict";
import { mkdtemp, mkdir, readFile, readdir, rm, symlink, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { resolve } from "node:path";
import test from "node:test";
import { buildShell, mergeShellAssets } from "./build-shell.mjs";

test("fresh builds work without a prior asset archive", async () => {
  const root = await mkdtemp(resolve(tmpdir(), "desktop-shell-fresh-"));
  try {
    const assets = resolve(root, "apps/shell/dist/assets");
    await buildShell({
      root,
      runBuild: async () => {
        await mkdir(assets, { recursive: true });
        await writeFile(resolve(assets, "index-1234ABcd.js"), "new entry");
      },
    });
    assert.equal(
      await readFile(resolve(root, ".artifacts/mistyberry-shell-assets/index-1234ABcd.js"), "utf8"),
      "new entry",
    );
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("successive clean builds retain old lazy imports while publishing only the latest HTML", async () => {
  const root = await mkdtemp(resolve(tmpdir(), "desktop-shell-upgrade-"));
  try {
    const distribution = resolve(root, "apps/shell/dist");
    const assets = resolve(distribution, "assets");
    await mkdir(assets, { recursive: true });
    await writeFile(resolve(distribution, "index.html"), "old HTML");
    await writeFile(resolve(assets, "foreign-12345678.js"), "incompatible");
    await writeFile(resolve(assets, "settings.json"), "unversioned settings");
    for (const version of ["old12345", "next1234", "last1234"]) {
      await buildShell({
        root,
        runBuild: async () => {
          await rm(distribution, { recursive: true });
          await mkdir(assets, { recursive: true });
          await writeFile(resolve(distribution, "index.html"), version);
          if (version === "old12345") {
            await writeFile(resolve(assets, "index-old12345.js"), 'import("./dialog-old12345.js")');
            await writeFile(resolve(assets, "dialog-old12345.js"), "old lazy dialog");
          } else {
            await writeFile(resolve(assets, `index-${version}.js`), version);
          }
        },
      });
      assert.equal(await readFile(resolve(distribution, "index.html"), "utf8"), version);
      assert.equal(
        await readFile(resolve(assets, "dialog-old12345.js"), "utf8"),
        "old lazy dialog",
      );
      assert.equal(
        await readFile(resolve(assets, "index-old12345.js"), "utf8"),
        'import("./dialog-old12345.js")',
      );
      assert.ok(!(await readdir(assets)).includes("settings.json"));
      assert.ok(!(await readdir(assets)).includes("foreign-12345678.js"));
    }
    assert.equal(await readFile(resolve(assets, "index-next1234.js"), "utf8"), "next1234");
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("immutable asset conflicts and symlinks fail without overwriting existing bytes", async () => {
  const root = await mkdtemp(resolve(tmpdir(), "desktop-shell-conflict-"));
  try {
    const source = resolve(root, "source");
    const destination = resolve(root, "destination");
    await mkdir(source);
    await mkdir(destination);
    await writeFile(resolve(source, "index-1234ABcd.js"), "replacement");
    await writeFile(resolve(destination, "index-1234ABcd.js"), "original");
    await assert.rejects(mergeShellAssets(source, destination), /conflicting content/);
    assert.equal(await readFile(resolve(destination, "index-1234ABcd.js"), "utf8"), "original");
    await rm(resolve(source, "index-1234ABcd.js"));
    await symlink(resolve(destination, "index-1234ABcd.js"), resolve(source, "link-1234ABcd.js"));
    await assert.rejects(mergeShellAssets(source, destination), /must not be a symlink/);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
