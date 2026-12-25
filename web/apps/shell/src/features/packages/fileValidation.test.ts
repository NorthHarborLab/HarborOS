import { describe, expect, it } from "vitest";
import { validatePackageFile } from "./fileValidation";

describe("validatePackageFile", () => {
  it("accepts non-empty .hpkg files and rejects others", () => {
    expect(validatePackageFile(new File(["abc"], "demo.hpkg"))).toBe("");
    expect(validatePackageFile(new File(["abc"], "demo.zip"))).toContain(".hpkg");
    expect(validatePackageFile(new File([], "empty.hpkg"))).toContain("空");
  });
});
