import type { DesktopHostPorts } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { createHostPortsClient, dispatchHostPorts } from "./hostPorts";

function service(): DesktopHostPorts {
  return {
    list: vi.fn(),
    createPreviewTicket: vi.fn(),
    terminateProcess: vi.fn(),
  };
}

describe("hostPorts iframe protocol", () => {
  it("forwards typed port listing, preview ticket creation and process termination", async () => {
    const capability = service();
    const client = createHostPortsClient(
      async (method, params) => (await dispatchHostPorts(method, params, capability)) as never,
    );

    await client.list();
    expect(capability.list).toHaveBeenCalledOnce();

    await client.list({
      search: "vite",
      protocol: "tcp",
      exposure: "loopback",
      pid: 4321,
    });
    expect(capability.list).toHaveBeenLastCalledWith({
      search: "vite",
      protocol: "tcp",
      exposure: "loopback",
      pid: 4321,
    });

    await client.createPreviewTicket(5173, { path: "/app/index.html" });
    expect(capability.createPreviewTicket).toHaveBeenCalledExactlyOnceWith(5173, {
      path: "/app/index.html",
    });

    await client.terminateProcess(4321, { force: true });
    expect(capability.terminateProcess).toHaveBeenCalledExactlyOnceWith(4321, { force: true });
  });

  it("rejects protocol-relative preview paths, out-of-range ports and invalid filters", async () => {
    const capability = service();
    for (const [method, params] of [
      ["hostPorts.list", { query: { protocol: "icmp" } }],
      ["hostPorts.list", { query: { exposure: "wan" } }],
      ["hostPorts.list", { query: { pid: 0 } }],
      ["hostPorts.createPreviewTicket", { port: 0 }],
      ["hostPorts.createPreviewTicket", { port: 70000 }],
      ["hostPorts.createPreviewTicket", { port: 5173, input: { path: "//evil.example" } }],
      ["hostPorts.createPreviewTicket", { port: 5173, input: { path: "http://evil.example" } }],
      ["hostPorts.terminateProcess", { pid: -1 }],
      ["hostPorts.terminateProcess", { pid: 100, input: { force: "yes" } }],
    ] as const) {
      await expect(dispatchHostPorts(method as never, params, capability)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
        status: 400,
      });
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when hostPorts capability is not bound", async () => {
    await expect(dispatchHostPorts("hostPorts.list", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
