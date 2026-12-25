import type { DesktopDevIsolatedInput } from "@desktop/contracts";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ref } from "vue";
import { request } from "../auth/api";
import { createDevWorkbenchBridge } from "./bridge";

vi.mock("../auth/api", () => ({ request: vi.fn(), requestStream: vi.fn() }));

const workspaceId = "188000000000000303";
const runId = "a".repeat(32);
const revision = "A".repeat(64);
const engine = "codex";
const paths = ["index.ts", "sub/一.js"];
const input: DesktopDevIsolatedInput = { runId, engine, prompt: "check 🐚\n", paths };
const files = paths.map((path) => ({ path, sizeBytes: 4 }));
const preview = {
  workspaceId,
  runId,
  engine,
  revision,
  network: "offline",
  profile: "本地",
  files,
};
const change = { path: "index.ts", before: "test", after: "代码\r\n" };
const result = { workspaceId, runId, engine, revision, output: "ok 🐚\t", changes: [change] };
const base = "/api/dev-agent/workspaces/" + workspaceId + "/isolated-agent/";
const permissions = ["dev.project/read", "dev.project/isolated", "dev.editor/read"];

function fixture() {
  const grants = ref(new Set(permissions));
  const active = ref(true);
  const controller = new AbortController();
  const bridge = createDevWorkbenchBridge({
    active: () => active.value,
    can: (permission) => grants.value.has(permission),
    signal: controller.signal,
  });
  const responses: (object | undefined)[] = [];
  const requests: { path: string; body: object }[] = [];
  vi.mocked(request).mockImplementation(async (path, init, parse) => {
    expect(init?.signal).toBe(controller.signal);
    expect(init?.method).toBe("POST");
    requests.push({ path: String(path), body: JSON.parse(String(init?.body)) });
    if (!responses.length) throw Error("unexpected request");
    const value = await responses.shift();
    return value === undefined ? undefined : parse!(JSON.stringify(value));
  });
  return {
    grants,
    active,
    controller,
    bridge,
    responses,
    requests,
    preview: () => bridge.previewIsolatedAgent(workspaceId, input),
    run: () => bridge.runIsolatedAgent(workspaceId, input, revision),
    cancel: () => bridge.cancelIsolatedAgent(workspaceId, runId),
  };
}

beforeEach(() => vi.resetAllMocks());

describe("isolated Agent bridge", () => {
  it("uses fixed endpoints and flat payloads, projects only selected fields and allows empty 204 cancellation", async () => {
    const f = fixture();
    f.responses.push(
      {
        ...preview,
        credential: "private",
        files: files.map((file) => ({ ...file, raw: "private" })),
      },
      { ...result, argv: ["private"], changes: [{ ...change, extra: "private" }] },
      undefined,
    );
    await expect(f.preview()).resolves.toEqual(preview);
    await expect(f.run()).resolves.toEqual(result);
    await expect(f.cancel()).resolves.toBeUndefined();
    expect(f.requests).toEqual([
      { path: base + "preview", body: input },
      { path: base + "run", body: { ...input, revision } },
      { path: base + "cancel", body: { runId } },
    ]);
  });

  it("checks direct bridge parameters even without the SDK dispatcher", async () => {
    const f = fixture();
    for (const change of [
      { paths: ["../x"] },
      { runId: "wrong" },
      { command: "arbitrary" },
      { credential: "private" },
    ]) {
      await expect(
        f.bridge.previewIsolatedAgent(workspaceId, { ...input, ...change }),
      ).rejects.toThrow();
      await expect(
        f.bridge.runIsolatedAgent(workspaceId, { ...input, ...change }, revision),
      ).rejects.toThrow();
    }
    await expect(f.bridge.runIsolatedAgent(workspaceId, input, "bad")).rejects.toThrow();
    await expect(f.bridge.cancelIsolatedAgent("../x", runId)).rejects.toThrow();
    await expect(f.bridge.cancelIsolatedAgent(workspaceId, "bad")).rejects.toThrow();
    expect(request).not.toHaveBeenCalled();
  });

  it("requires all grants before and after each operation including transient revocation", async () => {
    for (const name of ["preview", "run", "cancel"] as const) {
      for (const permission of permissions) {
        const f = fixture();
        f.grants.value.delete(permission);
        await expect(f[name]()).rejects.toMatchObject({ status: 403 });
        expect(f.requests).toHaveLength(0);
        f.grants.value.add(permission);
        f.responses.push(name === "preview" ? preview : name === "run" ? result : undefined);
        const response = f[name]();
        f.grants.value.delete(permission);
        f.grants.value.add(permission);
        await expect(response).rejects.toMatchObject({ status: 403 });
      }
    }
  });

  it("discards late responses after cancellation, another workspace, module close or access loss", async () => {
    for (const action of ["cancel", "preview", "close", "inactive"]) {
      const f = fixture();
      let finish!: (value: object) => void;
      f.responses.push(
        new Promise<object>((resolve) => {
          finish = resolve;
        }),
      );
      const old = f.run();
      if (action === "cancel") {
        f.responses.push(undefined);
        await f.cancel();
      } else if (action === "preview") {
        const next = "188000000000000404";
        f.responses.push({ ...preview, workspaceId: next });
        await f.bridge.previewIsolatedAgent(next, input);
      } else if (action === "close") f.controller.abort();
      else f.active.value = false;
      finish(result);
      await expect(old).rejects.toMatchObject({
        status: action === "close" || action === "inactive" ? 403 : 409,
      });
    }
  });

  it("rejects foreign identities and malformed previews or run output", async () => {
    const f = fixture();
    const wrong = [
      { workspaceId: "2" },
      { engine: "agy" },
      { runId: "b".repeat(32) },
      { revision: "f".repeat(64) },
    ];
    for (const bad of [
      ...wrong,
      { network: "public" },
      { profile: " label" },
      { profile: "a".repeat(65) },
      { profile: "\u202E" },
      { files: [] },
      { files: [files[0], files[0]] },
      { files: [files[0], { path: "new", sizeBytes: 0 }] },
      ...[-1, 1.5, 65537, "2"].map((sizeBytes) => ({
        files: [{ ...files[0], sizeBytes }, files[1]],
      })),
    ]) {
      f.responses.push({ ...preview, ...bad });
      await expect(f.preview()).rejects.toThrow();
    }
    for (const bad of [
      ...wrong,
      { revision: "B".repeat(64) },
      { changes: [change, change] },
      { changes: [{ ...change, path: "unselected" }] },
      { output: "a".repeat(32769) },
      { output: "\u202E" },
      { output: "\udfff" },
      ...["中".repeat(21846), "\u0000", "\ud800", "\u2066"].flatMap((text) => [
        { changes: [{ ...change, before: text }] },
        { changes: [{ ...change, after: text }] },
      ]),
    ]) {
      f.responses.push({ ...result, ...bad });
      await expect(f.run()).rejects.toThrow();
    }
    f.responses.push(undefined, undefined, { token: "unexpected" });
    await expect(f.run()).rejects.toThrow();
    await expect(f.preview()).rejects.toThrow();
    await expect(f.cancel()).rejects.toThrow();
  });

  it("enforces separate input and output UTF-8 budgets including limits", async () => {
    const f = fixture();
    const selected = ["a", "b", "c", "d", "e"];
    const large = { ...input, paths: selected };
    const text = "🐚".repeat(16384);
    const changes = selected.map((path, i) => ({
      path,
      before: i === 4 ? "" : text,
      after: i === 4 ? "" : text,
    }));
    const view = {
      ...preview,
      network: "proxy",
      files: selected.map((path, i) => ({ path, sizeBytes: i === 4 ? 0 : 65536 })),
    };
    const output = { ...result, changes, output: "x".repeat(32768) };
    f.responses.push(view, output, {
      ...view,
      files: selected.map((path) => ({ path, sizeBytes: 65536 })),
    });
    await expect(f.bridge.previewIsolatedAgent(workspaceId, large)).resolves.toEqual(view);
    await expect(f.bridge.runIsolatedAgent(workspaceId, large, revision)).resolves.toEqual(output);
    await expect(f.bridge.previewIsolatedAgent(workspaceId, large)).rejects.toThrow();
    for (const key of ["before", "after"]) {
      f.responses.push({
        ...output,
        changes: changes.map((row) => (row.path === "e" ? { ...row, [key]: "a" } : row)),
      });
      await expect(f.bridge.runIsolatedAgent(workspaceId, large, revision)).rejects.toThrow();
    }
  });
});
