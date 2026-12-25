import type { DesktopHostDocker } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchHostDocker } from "./hostDocker";
import { createHostDockerClient } from "./hostDockerClient";

function service(): DesktopHostDocker {
  return {
    overview: vi.fn(),
    containers: vi.fn(),
    containerAction: vi.fn(),
    containerLogs: vi.fn(),
    createExecTicket: vi.fn(),
    stacks: vi.fn(),
    readStack: vi.fn(),
    saveStack: vi.fn(),
    startStackJob: vi.fn(),
    getStackJob: vi.fn(),
    images: vi.fn(),
    pullImage: vi.fn(),
    getImageJob: vi.fn(),
    removeImage: vi.fn(),
    prune: vi.fn(),
    networks: vi.fn(),
    volumes: vi.fn(),
  };
}

describe("hostDocker iframe protocol", () => {
  it("forwards typed container, compose stack, image, prune, network and volume operations", async () => {
    const capability = service();
    const client = createHostDockerClient(
      async (method, params) => (await dispatchHostDocker(method, params, capability)) as never,
    );

    await client.overview();
    expect(capability.overview).toHaveBeenCalledOnce();

    await client.containers({ all: true, search: "redis", sortBy: "memory", sortOrder: "desc" });
    expect(capability.containers).toHaveBeenCalledExactlyOnceWith({
      all: true,
      search: "redis",
      sortBy: "memory",
      sortOrder: "desc",
    });

    await client.containerAction("c9f12a3b4d5e", { action: "restart" });
    expect(capability.containerAction).toHaveBeenCalledExactlyOnceWith("c9f12a3b4d5e", {
      action: "restart",
    });

    await client.containerLogs("c9f12a3b4d5e", { tail: 200, timestamps: true });
    expect(capability.containerLogs).toHaveBeenCalledExactlyOnceWith("c9f12a3b4d5e", {
      tail: 200,
      timestamps: true,
    });

    await client.createExecTicket("c9f12a3b4d5e", { shell: "/bin/sh", cols: 100, rows: 30 });
    expect(capability.createExecTicket).toHaveBeenCalledExactlyOnceWith("c9f12a3b4d5e", {
      shell: "/bin/sh",
      cols: 100,
      rows: 30,
    });

    await client.stacks();
    await client.readStack("monitoring");
    await client.saveStack("monitoring", { content: "services:\n  redis:\n    image: redis:7\n" });
    await client.startStackJob("monitoring", { action: "up", removeOrphans: true });
    await client.getStackJob("stack-job-1", 5);
    expect(capability.getStackJob).toHaveBeenCalledExactlyOnceWith("stack-job-1", 5);

    await client.images();
    await client.pullImage({ reference: "nginx:1.27-alpine" });
    await client.getImageJob("img-job-1", 0);
    await client.removeImage("sha256:abcdef0123456789", true);
    await client.prune("images");
    await client.networks();
    await client.volumes();
    expect(capability.prune).toHaveBeenCalledExactlyOnceWith("images");
  });

  it("rejects path traversal stack names, invalid container actions and bad prune targets", async () => {
    const capability = service();
    for (const [method, params] of [
      ["hostDocker.containerAction", { id: "../bad", input: { action: "start" } }],
      ["hostDocker.containerAction", { id: "abc123", input: { action: "exec" } }],
      ["hostDocker.readStack", { name: "../etc" }],
      ["hostDocker.saveStack", { name: "app/stack", input: { content: "services: {}" } }],
      ["hostDocker.pullImage", { input: { reference: "nginx:alpine --privileged" } }],
      ["hostDocker.prune", { target: "everything" }],
    ] as const) {
      await expect(dispatchHostDocker(method as never, params, capability)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
        status: 400,
      });
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when hostDocker capability is not bound", async () => {
    await expect(dispatchHostDocker("hostDocker.overview", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
