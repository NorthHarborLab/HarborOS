import { expect, it } from "vitest";
import { MAX_PACKAGE_BYTES, validatePackageFile } from "./fileValidation";

it("accepts nonempty signed package candidates within the size limit", () => {
  expect(validatePackageFile(new File(["test"], "Fixture.MBPKG"))).toBe("");
  expect(validatePackageFile(new File([], "empty.mbpkg"), "en-US")).toContain("empty");
  expect(validatePackageFile(new File(["test"], "legacy.hpkg"))).toContain(".mbpkg");
  expect(validatePackageFile(new File(["test"], "raw.zip"))).toContain(".mbpkg");
  const oversized = new File([], "large.mbpkg");
  Object.defineProperty(oversized, "size", { value: MAX_PACKAGE_BYTES + 1 });
  expect(validatePackageFile(oversized, "en-US")).toContain("64 MiB");
});
