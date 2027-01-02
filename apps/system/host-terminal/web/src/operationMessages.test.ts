import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, expect, it } from "vitest";
import { operationMessage } from "./operationMessages";

afterEach(() => setDesktopLocale());

it("keeps remote names literal when translating notifications", () => {
  const path = "/demo/{0}/README.md";
  expect(operationMessage("saved", path)).toBe("已保存远程文件：" + path);
  setDesktopLocale("en-US");
  expect(operationMessage("saved", path)).toBe("Saved remote file: " + path);
  expect(operationMessage("permissions", "0600", path)).toBe("Set permissions to 0600 for " + path);
});
