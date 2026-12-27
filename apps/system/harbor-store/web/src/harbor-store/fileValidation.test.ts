import { expect, it } from "vitest";
import { MAX_PACKAGE_BYTES, validatePackageFile } from "./fileValidation";

it("accepts nonempty signed package candidates within the size limit", () => {
  expect(validatePackageFile(new File(["test"], "Fixture.HPKG"))).toBe("");
  expect(validatePackageFile(new File([], "empty.hpkg"), "en-US")).toContain("empty");
  expect(validatePackageFile(new File(["test"], "raw.zip"))).toContain(".hpkg");
  const oversized = new File([], "large.hpkg");
  Object.defineProperty(oversized, "size", { value: MAX_PACKAGE_BYTES + 1 });
  expect(validatePackageFile(oversized, "en-US")).toContain("64 MiB");
});
