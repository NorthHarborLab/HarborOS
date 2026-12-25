import { describe, expect, it } from "vitest";
import { DEFAULT_LOGIN_PAGE, LOGIN_PAGE_VARIANTS, parseLoginPageVariant } from "./loginAppearance";

describe("login appearance", () => {
  it.each(LOGIN_PAGE_VARIANTS)("accepts configured variant %s", (variant) => {
    expect(parseLoginPageVariant({ loginPage: variant })).toBe(variant);
  });

  it("uses the stable default for missing or invalid configuration", () => {
    expect(parseLoginPageVariant({})).toBe(DEFAULT_LOGIN_PAGE);
    expect(parseLoginPageVariant({ loginPage: "unknown" })).toBe(DEFAULT_LOGIN_PAGE);
    expect(parseLoginPageVariant(null)).toBe(DEFAULT_LOGIN_PAGE);
  });
});
