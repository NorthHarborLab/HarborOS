import { expect, it } from "vitest";
import { editableFieldsAfterAccess, settingsAfterRefresh } from "./permissions";

it("keeps edit fields from the dedicated access endpoint when GET returns an empty projection", () => {
  const refreshed = settingsAfterRefresh(
    {
      editableFields: [],
      id: "global",
      providers: [],
      readableFields: ["providers"],
      version: "0",
    },
    ["providers", "models"],
  );
  expect(refreshed.editableFields).toEqual(["providers", "models"]);
  expect(refreshed.snapshot.editableFields).toEqual([]);
  expect(refreshed.snapshot.version).toBe("0");
});

it("fails closed when the edit action or access response is unavailable", () => {
  expect(editableFieldsAfterAccess(false, ["providers"])).toEqual([]);
  expect(editableFieldsAfterAccess(true, undefined)).toEqual([]);
  expect(editableFieldsAfterAccess(true, ["providers"])).toEqual(["providers"]);
});
