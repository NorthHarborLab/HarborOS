import { describe, expect, it } from "vitest";
import { validatePackageFile } from "./fileValidation";

describe("validatePackageFile", () => {
  it("accepts non-empty .mbpkg files and rejects others", () => {
    expect(validatePackageFile(new File(["abc"], "demo.mbpkg"))).toBe("");
    expect(validatePackageFile(new File(["abc"], "legacy.hpkg"))).toContain(".mbpkg");
    expect(validatePackageFile(new File(["abc"], "demo.zip"))).toContain(".mbpkg");
    expect(validatePackageFile(new File([], "empty.mbpkg"))).toContain("空");
  });
});
