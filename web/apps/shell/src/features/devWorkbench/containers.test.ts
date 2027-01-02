import { beforeEach, describe, expect, it, vi } from "vitest";
import { request } from "../auth/api";
import { createDevWorkbenchBridge } from "./bridge";

vi.mock("../auth/api", () => ({ request: vi.fn(), requestStream: vi.fn() }));

const projectId = "188000000000000101";
const workspaceId = "188000000000000202";
const root = "/local/source";
const binding = { projectId, workspaceId, root, transport: "ssh" };
const target = {
  ...binding,
  host: "build.remote",
  user: "1000:1000",
  directory: "/separate/target",
  containerId: "a".repeat(64),
  revision: "A".repeat(64),
};
const ticket = {
  title: "workspace:" + target.revision,
  targetKind: "docker-exec",
  expiresAt: "later",
  wsPath: "/api/host/terminal/ws/once",
};
const discover = "/api/dev-agent/workspaces/" + workspaceId + "/container";
const inspect = "/api/host/docker/workspaces/" + workspaceId + "/inspect";
const issue = "/api/host/docker/workspaces/" + workspaceId + "/exec-ticket";
const permissions = [
  "dev.project/read",
  "dev.project/container",
  "host.terminal/read",
  "host.terminal/connect",
  "host.docker/read",
  "host.docker/manage",
];

function fixture() {
  const grants = new Set(permissions);
  const controller = new AbortController();
  const bridge = createDevWorkbenchBridge({
    active: () => true,
    signal: controller.signal,
    can: (p) => grants.has(p),
    origin: () => "https://mistyberry.example",
  });
  const responses: object[] = [];
  const paths: string[] = [];
  vi.mocked(request).mockImplementation(async (path, init, parse) => {
    paths.push(String(path));
    expect(init?.method).toBe("POST");
    expect(init?.signal).toBe(controller.signal);
    if (path === issue)
      expect(JSON.parse(String(init?.body))).toEqual({ revision: target.revision });
    else {
      expect([discover, inspect]).toContain(path);
      expect(init?.body).toBeUndefined();
    }
    const row = await responses.shift();
    if (!row) throw new Error("unexpected request");
    return parse!(JSON.stringify(row));
  });
  return {
    grants,
    controller,
    paths,
    responses,
    preview: () => bridge.workspaceContainer(projectId, workspaceId, root),
    connect: () => bridge.containerTerminal(projectId, workspaceId, root, target.revision, 100, 25),
  };
}

beforeEach(() => vi.resetAllMocks());

describe("SSH container bridge", () => {
  it("resolves only through Host and re-inspects the SSH target before returning the scoped ticket", async () => {
    const f = fixture();
    f.grants.delete("host.docker/manage");
    f.responses.push({ ...binding, host: "ignored" }, { ...target, credentials: "ignored" });
    await expect(f.preview()).resolves.toEqual(target);
    await expect(f.connect()).rejects.toMatchObject({ status: 403 });
    f.grants.add("host.docker/manage");
    f.responses.push(
      binding,
      target,
      { ...ticket, wsUrl: "https://other.invalid" },
      binding,
      target,
    );
    await expect(f.connect()).resolves.toEqual({ wsUrl: "wss://mistyberry.example" + ticket.wsPath });
    expect(f.paths).toEqual([discover, inspect, discover, inspect, issue, discover, inspect]);
  });

  it("rejects unknown transports and mismatched project, workspace or root without falling back", async () => {
    for (const change of [
      { projectId: "12" },
      { workspaceId: "13" },
      { root: "/remote" },
      { transport: "other" },
      { transport: null },
    ]) {
      const f = fixture();
      f.responses.push({ ...target, ...change });
      await expect(f.preview()).rejects.toMatchObject({ status: 409 });
      expect(f.paths).toEqual([discover]);
    }
    for (const change of [
      { projectId: "12" },
      { workspaceId: "13" },
      { root: "/remote" },
      { transport: "local" },
      { transport: undefined },
      { transport: "other" },
      { host: "ssh://remote" },
      { directory: "/bad/../x" },
      { user: "0:0" },
    ]) {
      const f = fixture();
      f.responses.push(binding, { ...target, ...change });
      await expect(f.connect()).rejects.toMatchObject({ status: 409 });
      expect(f.paths).toEqual([discover, inspect]);
    }
    const f = fixture();
    f.responses.push(binding, Promise.reject(new Error("offline")));
    await expect(f.connect()).rejects.toThrow("offline");
    expect(f.paths).toEqual([discover, inspect]);
  });

  it("discards tickets when the connection switches transport or any target field changes", async () => {
    for (const change of [
      { host: "other" },
      { directory: "/other" },
      { user: "42:42" },
      { containerId: "b".repeat(64) },
      { revision: "B".repeat(64) },
      { transport: "local" },
      { transport: undefined },
    ]) {
      const next =
        "transport" in change ? [{ ...target, ...change }] : [binding, { ...target, ...change }];
      const before = fixture();
      before.responses.push(binding, target, ...next);
      const preview = await before.preview();
      Object.assign(preview, change);
      await expect(before.connect()).rejects.toMatchObject({ status: 409 });
      expect(before.paths).not.toContain(issue);
      const after = fixture();
      after.responses.push(binding, target, ticket, ...next);
      await expect(after.connect()).rejects.toMatchObject({ status: 409 });
      expect(after.paths).toContain(issue);
    }
  });

  it("discards unscoped and cross-origin tickets before rechecking the target", async () => {
    for (const change of [
      { wsPath: "wss://other.invalid/api/host/terminal/ws/once" },
      { wsPath: ticket.wsPath + "?target=other" },
      { title: "workspace:" + "B".repeat(64) },
      { targetKind: "remote" },
    ]) {
      const f = fixture();
      f.responses.push(binding, target, { ...ticket, ...change });
      await expect(f.connect()).rejects.toThrow();
      expect(f.paths).toEqual([discover, inspect, issue]);
    }
  });

  it("rechecks every grant at each remote request boundary", async () => {
    const sequence = [binding, target, ticket, binding, target];
    for (const permission of permissions) {
      for (let index = 0; index < sequence.length; index++) {
        const f = fixture();
        f.responses.push(...sequence.slice(0, index), {
          toJSON() {
            f.grants.delete(permission);
            return sequence[index];
          },
        });
        await expect(f.connect()).rejects.toMatchObject({ status: 403 });
        expect(f.paths).toHaveLength(index + 1);
      }
    }
  });

  it("rejects late SSH previews and tickets after a newer preview or the module closing", async () => {
    for (const stage of ["preview", "ticket", "close"]) {
      const f = fixture();
      let release!: (value: object) => void;
      const wait = new Promise<object>((resolve) => {
        release = resolve;
      });
      if (stage === "ticket") f.responses.push(binding, target);
      else f.responses.push(binding);
      f.responses.push(wait);
      const previous = stage === "ticket" ? f.connect() : f.preview();
      await vi.waitFor(() => expect(f.responses).toHaveLength(0));
      if (stage === "close") f.controller.abort();
      else {
        const next = { ...target, transport: "local" };
        f.responses.push(next);
        await expect(f.preview()).resolves.toEqual(next);
      }
      release(stage === "ticket" ? ticket : target);
      await expect(previous).rejects.toMatchObject({ status: stage === "close" ? 403 : 409 });
      expect(f.responses).toHaveLength(0);
    }
  });
});
