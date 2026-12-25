import type { DesktopHostServices } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchHostServices } from "./hostServices";
import { createHostServicesClient } from "./hostServicesClient";

function service(): DesktopHostServices {
  return {
    list: vi.fn(),
    detail: vi.fn(),
    logs: vi.fn(),
    control: vi.fn(),
    daemonReload: vi.fn(),
    setFavorite: vi.fn(),
  };
}

describe("hostServices iframe protocol", () => {
  it("forwards typed list, detail, logs, control, daemonReload and setFavorite calls", async () => {
    const capability = service();
    const client = createHostServicesClient(
      async (method, params) => (await dispatchHostServices(method, params, capability)) as never,
    );

    await client.list();
    expect(capability.list).toHaveBeenLastCalledWith();

    await client.list({
      search: "nginx",
      state: "running",
      sortBy: "cpu",
      sortOrder: "desc",
      page: 1,
      pageSize: 50,
    });
    expect(capability.list).toHaveBeenLastCalledWith({
      search: "nginx",
      state: "running",
      sortBy: "cpu",
      sortOrder: "desc",
      page: 1,
      pageSize: 50,
    });

    await client.list({ sortBy: "unitFileState", sortOrder: "asc" });
    expect(capability.list).toHaveBeenLastCalledWith({ sortBy: "unitFileState", sortOrder: "asc" });

    await client.detail("nginx.service");
    expect(capability.detail).toHaveBeenCalledExactlyOnceWith("nginx.service");

    await client.logs("postgresql@16-main.service", { lines: 200, search: "error" });
    expect(capability.logs).toHaveBeenCalledExactlyOnceWith("postgresql@16-main.service", {
      lines: 200,
      search: "error",
    });

    await client.control("nginx.service", "restart");
    expect(capability.control).toHaveBeenCalledExactlyOnceWith("nginx.service", "restart");

    await client.daemonReload();
    expect(capability.daemonReload).toHaveBeenCalledOnce();

    await client.setFavorite("nginx.service", true);
    expect(capability.setFavorite).toHaveBeenCalledExactlyOnceWith("nginx.service", true);
  });

  it("rejects non-service units, path traversal, invalid actions and out-of-range pagination", async () => {
    const capability = service();
    for (const [method, params] of [
      ["hostServices.detail", { unitName: "../etc/passwd.service" }],
      ["hostServices.detail", { unitName: "nginx" }],
      ["hostServices.detail", { unitName: "nginx.socket" }],
      ["hostServices.detail", { unitName: "nginx .service" }],
      ["hostServices.list", { query: { state: "unknown" } }],
      ["hostServices.list", { query: { sortBy: "disk" } }],
      ["hostServices.list", { query: { sortOrder: "up" } }],
      ["hostServices.list", { query: { page: 0, pageSize: 20 } }],
      ["hostServices.list", { query: { page: 1, pageSize: 501 } }],
      ["hostServices.logs", { unitName: "nginx.service", query: { lines: 0 } }],
      ["hostServices.control", { unitName: "nginx.service", action: "kill" }],
      ["hostServices.daemonReload", { extra: true }],
      ["hostServices.setFavorite", { unitName: "nginx.service", favorite: "true" }],
      ["hostServices.exec", { cmd: "systemctl" }],
    ] as const) {
      await expect(dispatchHostServices(method as never, params, capability)).rejects.toMatchObject(
        {
          code: "INVALID_ARGUMENT",
          status: 400,
        },
      );
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when hostServices capability is not bound", async () => {
    await expect(dispatchHostServices("hostServices.list", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
