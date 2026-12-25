import { describe, expect, it, vi } from "vitest";
import {
  createDesktopOperationBridge,
  createDesktopOperationClient,
  defineDesktopOperations,
  type DesktopOperationContract,
} from "./operations";

interface Operations {
  "sample.read": DesktopOperationContract<{ id: string }, { name: string }>;
}

describe("desktop operation declarations", () => {
  it("shares one declaration between a typed client and an allowlisted bridge", async () => {
    const declaration = defineDesktopOperations<Operations>(["sample.read"]);
    const bridge = createDesktopOperationBridge(declaration, {
      "sample.read": ({ id }) => ({ name: id }),
    });
    const invoke = vi.fn((method: string, input: unknown) => bridge.dispatch(method, input));
    const client = createDesktopOperationClient(declaration, invoke);
    await expect(client["sample.read"]({ id: "42" })).resolves.toEqual({ name: "42" });
    expect(invoke).toHaveBeenCalledWith("sample.read", { id: "42" });
    await expect(bridge.dispatch("sample.write", {})).rejects.toThrow(/not declared/);
  });

  it("enforces the bridge authorization hook before invoking handlers", async () => {
    const declaration = defineDesktopOperations<Operations>(["sample.read"]);
    const handler = vi.fn(() => ({ name: "hidden" }));
    const bridge = createDesktopOperationBridge(
      declaration,
      { "sample.read": handler },
      () => false,
    );
    await expect(bridge.dispatch("sample.read", { id: "42" })).rejects.toThrow(/not authorized/);
    expect(handler).not.toHaveBeenCalled();
  });
});
