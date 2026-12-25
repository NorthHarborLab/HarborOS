import { describe, expect, it } from "vitest";
import { createHostLadderClient } from "./hostLadderClient";
import { dispatchHostLadder } from "./hostLadder";

describe("hostLadder", () => {
  it("checks capability and rejects unsupported network actions before forwarding", async () => {
    const app = createHostLadderClient(async () => {
      throw new Error("Unexpected dispatch");
    });
    await expect(dispatchHostLadder("hostLadder.state", {})).rejects.toMatchObject({ status: 403 });
    await expect(
      dispatchHostLadder("hostLadder.control", { action: "restart", version: 1, pending: "" }, app),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchHostLadder("hostLadder.save", { version: 1, policy: { settings: {} } }, app),
    ).rejects.toMatchObject({ status: 400 });
  });
  it("only passes the explicit version, action and pending token to network control", async () => {
    const calls: object[] = [];
    const app = createHostLadderClient(async <T>(method: string, input: object): Promise<T> => {
      calls.push({ method, input });
      throw new Error("Forwarded");
    });
    const request = { version: 2, action: "rollback", pending: "deadline" };
    await expect(
      dispatchHostLadder("hostLadder.control", { ...request, config: "ignored" }, app),
    ).rejects.toThrow("Forwarded");
    expect(calls).toEqual([{ method: "hostLadder.control", input: request }]);
  });
});
