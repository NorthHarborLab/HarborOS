import assert from "node:assert/strict";
import { test } from "node:test";
import { selectApplications } from "./module-runner-options.mjs";

const applications = [
  { name: "permission-management" },
  { name: "secret-management" },
  { name: "user-management" },
];

test("selects one or more named modules and preserves the shell flag", () => {
  const selection = selectApplications(
    "dev",
    ["permission-management", "secret-management", "--shell"],
    applications,
  );

  assert.deepEqual(
    selection.applications.map(({ name }) => name),
    ["permission-management", "secret-management"],
  );
  assert.equal(selection.includeShell, true);
});

for (const action of ["dev", "preview"])
  test(`requires an explicit module selection for ${action}`, () => {
    assert.throws(
      () => selectApplications(action, [], applications),
      new RegExp(`No modules selected for ${action}`),
    );
  });

test("allows an explicit all-modules development run", () => {
  const selection = selectApplications("dev", ["--all", "--shell"], applications);

  assert.deepEqual(selection.applications, applications);
  assert.equal(selection.includeShell, true);
});

test("rejects mixing explicit module names with the all flag", () => {
  assert.throws(
    () => selectApplications("preview", ["permission-management", "--all"], applications),
    /cannot be combined with --all/,
  );
});

test("keeps all modules as the default for non-server actions", () => {
  assert.deepEqual(selectApplications("build", [], applications).applications, applications);
});

test("rejects unknown module names", () => {
  assert.throws(
    () => selectApplications("dev", ["missing-module"], applications),
    /Unknown module: missing-module/,
  );
});
