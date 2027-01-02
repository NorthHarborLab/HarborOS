import { test } from "node:test";
import assert from "node:assert/strict";
import { mkdtempSync, mkdirSync, writeFileSync, rmSync, symlinkSync } from "node:fs";
import { tmpdir } from "node:os";
import { resolve } from "node:path";
import { checkDesktopSdk, sdkIntegrity } from "./desktop-sdk-lock.mjs";
import { checkModule } from "./check-module-boundaries.mjs";

function fixture(t, dependencies = {}) {
  const directory = mkdtempSync(resolve(tmpdir(), "desktop-boundary-test-"));
  t.after(() => rmSync(directory, { recursive: true, force: true }));
  mkdirSync(resolve(directory, "src"));
  mkdirSync(resolve(directory, "vendor"));
  writeFileSync(resolve(directory, "vendor/sdk-2.0.0.tgz"), "fixture");
  writeFileSync(resolve(directory, "pnpm-lock.yaml"), "lockfileVersion: '9.0'\n");
  writeFileSync(
    resolve(directory, "package.json"),
    JSON.stringify({
      dependencies: { "@mistyberry/desktop-sdk": "file:vendor/sdk-2.0.0.tgz", ...dependencies },
    }),
  );
  return { directory, name: "fixture" };
}

test("allows local code and a portable versioned SDK artifact without enforcing its version", (t) => {
  const app = fixture(t);
  writeFileSync(resolve(app.directory, "src/local.css"), "");
  writeFileSync(
    resolve(app.directory, "src/App.ts"),
    'import { createDesktopClient } from "@mistyberry/desktop-sdk"; import "./local.css";',
  );
  assert.deepEqual(checkModule(app), []);
});
for (const source of [
  'export { secret } from "../../other/src/model";',
  'const module = import("../../other/src/App.vue");',
  'const module = require("../../other/src/api");',
  'const url = new URL("../../other/src/worker.ts", import.meta.url);',
  '@import "../../other/src/style.css";',
  'const source = "unused"; import "/workspace/web/desktop/packages/sdk/src/index.ts";',
  'import { createDesktopClient } from "@desktop/sdk";',
]) {
  test(`rejects source dependency: ${source}`, (t) => {
    const app = fixture(t);
    writeFileSync(resolve(app.directory, "src/import.ts"), source);
    assert.match(
      checkModule(app).join("\n"),
      /cross-project import|absolute source reference|private framework import/,
    );
  });
}
for (const dependency of ["workspace:*", "link:../other", "file:../../desktop-sdk.tgz"]) {
  test(`rejects nonportable package dependency ${dependency}`, (t) => {
    const app = fixture(t, { "@fixture/other": dependency });
    assert.match(checkModule(app).join("\n"), /source dependency|nonportable dependency/);
  });
}
test("rejects aliases and compiler configuration that reach sibling project source", (t) => {
  const app = fixture(t);
  writeFileSync(
    resolve(app.directory, "tsconfig.json"),
    JSON.stringify({ compilerOptions: { paths: { "@sibling/*": ["../other/src/*"] } } }),
  );
  assert.match(checkModule(app).join("\n"), /cross-project import/);
});
test("rejects source symlinks instead of following them outside the project", (t) => {
  const app = fixture(t);
  symlinkSync("../../other", resolve(app.directory, "src/other"));
  assert.match(checkModule(app).join("\n"), /source symlink/);
});
test("requires the SDK artifact and lockfile to travel with the project", (t) => {
  const app = fixture(t);
  rmSync(resolve(app.directory, "vendor/sdk-2.0.0.tgz"));
  rmSync(resolve(app.directory, "pnpm-lock.yaml"));
  assert.equal(
    checkModule(app).filter((error) => error.startsWith("missing portable dependency artifact"))
      .length,
    2,
  );
});

for (const extension of ["ts", "vue", "js"]) {
  test(`resolves extensionless local ${extension} imports and directory indexes`, (t) => {
    const app = fixture(t);
    mkdirSync(resolve(app.directory, "src/nested"));
    writeFileSync(resolve(app.directory, `src/local.${extension}`), "");
    writeFileSync(resolve(app.directory, `src/nested/index.${extension}`), "");
    writeFileSync(resolve(app.directory, "src/App.ts"), 'import "./local"; import "./nested";');
    assert.deepEqual(checkModule(app), []);
  });
}
test("resolves local assets with Vite queries and URL directory bases", (t) => {
  const app = fixture(t);
  writeFileSync(resolve(app.directory, "src/icon.svg"), "<svg/>");
  writeFileSync(
    resolve(app.directory, "src/App.ts"),
    'import "./icon.svg?url"; const icon = new URL("./icon.svg#symbol", import.meta.url); const base = new URL("./", import.meta.url);',
  );
  assert.deepEqual(checkModule(app), []);
});
test("rejects moved CSS imports whose target remains inside the module but no longer exists", (t) => {
  const app = fixture(t);
  mkdirSync(resolve(app.directory, "src/local"));
  writeFileSync(resolve(app.directory, "src/local/style.css"), '@import "../../ui/src/theme.css";');
  assert.match(checkModule(app).join("\n"), /missing relative import.*theme\.css/);
});
test("does not treat an empty directory as a valid module import", (t) => {
  const app = fixture(t);
  mkdirSync(resolve(app.directory, "src/empty"));
  writeFileSync(resolve(app.directory, "src/App.ts"), 'import "./empty";');
  assert.match(checkModule(app).join("\n"), /missing relative import/);
});

test("distinguishes quoted fixture code from actual imports in Vue scripts", (t) => {
  const app = fixture(t);
  const file = resolve(app.directory, "src/Test.vue");
  writeFileSync(file, `<script setup>const sample = 'import "/fixture"';</script>`);
  assert.deepEqual(checkModule(app), []);
  writeFileSync(file, `<script setup>import /* comment */ "/fixture";</script>`);
  assert.match(checkModule(app).join("\n"), /absolute source reference/);
});

test("checks each desktop SDK consumer against its own immutable release", (t) => {
  const { directory } = fixture(t);
  const lock = {
    archives: { "1.0.0": sdkIntegrity("first"), "3.0.0": sdkIntegrity("second") },
    applications: { first: "1.0.0", second: "3.0.0" },
  };
  const first = "vendor/mistyberry-desktop-sdk-1.0.0.tgz";
  const second = "vendor/mistyberry-desktop-sdk-3.0.0.tgz";
  writeFileSync(resolve(directory, first), "first");
  writeFileSync(resolve(directory, second), "second");
  const check = (id, file) => checkDesktopSdk(lock, id, directory, "file:" + file);
  assert.equal(check("first", first), undefined);
  assert.equal(check("second", second), undefined);
  assert.match(check("unknown", first), /未登记/);
  assert.match(check("first", second), /版本/);
  assert.match(check("second", first), /版本/);
  writeFileSync(resolve(directory, first), "second");
  assert.match(check("first", first), /内容/);
  rmSync(resolve(directory, second));
  assert.match(check("second", second), /缺失/);
});
