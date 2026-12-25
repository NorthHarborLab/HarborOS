import { expect, it } from "vitest";
import { executionStatus } from "./status";

it("localizes known execution states and preserves unknown wire values", () => {
  expect(executionStatus("pending")).toBe("排队中");
  expect(executionStatus("failed")).toBe("失败");
  expect(executionStatus("unknown")).toBe("unknown");
  expect(executionStatus("provider-paused")).toBe("provider-paused");
  expect(executionStatus(undefined)).toBe("—");
});
