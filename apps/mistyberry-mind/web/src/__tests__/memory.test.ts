import { readFileSync } from "node:fs";
import { parse } from "vue/compiler-sfc";
import { describe, expect, it } from "vitest";
import { memoryDraft, memoryWrite, linkTargets, projectMemories, validProject } from "../memory";
import { createMindPreviewBackend } from "../previewMock";
import type { MindMemoryItemDto } from "../types";
const current: MindMemoryItemDto = {
  memoryId: "current",
  title: "Language",
  content: "English",
  kind: "preference",
  projectId: "Project",
  status: "active",
  purpose: "chat",
  sensitivity: "normal",
  evidenceCount: 2,
  version: 7,
  updatedAtMs: 100,
  locked: true,
  relatedIds: ["friend"],
};

describe("memory scope", () => {
  it("allows personal and bounded Unicode project names", () => {
    for (const key of ["", "  ", "项目-1_试验.A", "A".repeat(64)])
      expect(validProject(key)).toBe(true);
    for (const key of ["x/y", "A B", "A".repeat(65)]) expect(validProject(key)).toBe(false);
  });
  it("keeps pending changes visible and suppresses expired or differently scoped entries", () => {
    const pending = { ...current, status: "pending" as const, memoryId: "proposal" };
    const rows = [
      current,
      pending,
      { ...current, expiresAtMs: 999 },
      { ...current, projectId: "project" },
      { ...current, projectId: "" },
    ];
    expect(projectMemories(rows, current.projectId, "english", 999)).toEqual([pending, current]);
    expect(projectMemories(rows, current.projectId, "missing")).toEqual([]);
    expect(rows[0]).toBe(current);
  });
  it("omits self-links and links outside the active scope, purpose or sensitivity", () => {
    const friend = { ...current, memoryId: "friend" };
    const rows: MindMemoryItemDto[] = [
      friend,
      current,
      { ...friend, purpose: "journal" },
      { ...friend, projectId: "" },
      { ...friend, status: "pending" },
      { ...friend, sensitivity: "local_only" },
      { ...friend, expiresAtMs: 123 },
    ];
    expect(linkTargets(rows, memoryDraft(current.projectId, current))).toEqual([friend]);
  });
  it("binds corrections to their version and preserves expiry by default", () => {
    const draft = memoryDraft(current.projectId, current);
    draft.content = " 中文 ";
    draft.relatedIds.length = 0;
    const body = memoryWrite(draft, "correct");
    expect(body).toMatchObject({
      projectId: "Project",
      expectedVersion: 7,
      action: "correct",
      memoryId: "current",
      content: "中文",
      locked: true,
    });
    expect(JSON.parse(JSON.stringify(body))).not.toHaveProperty("ttlHours");
    expect(body).not.toHaveProperty("status");
    expect(current.relatedIds).toEqual(["friend"]);
    expect(current.content).toBe("English");
  });
  it("rejects a stale delete and preserves the corrected version in preview", async () => {
    const handler = createMindPreviewBackend().handlers["appBackend.request"]!;
    const send = async (method: string, path: string, body?: object) =>
      (await handler({ method, path, body })) as { status: number; bodyText: string };
    const result = await send(
      "POST",
      "/memories",
      memoryWrite({ ...memoryDraft(""), title: "Language", content: "English" }, "upsert"),
    );
    const first = JSON.parse(result.bodyText) as MindMemoryItemDto;
    const url = "/memories/" + encodeURIComponent(first.memoryId);
    const corrected = memoryDraft("", first);
    corrected.content = "French";
    await send("POST", "/memories", memoryWrite(corrected, "correct"));
    expect((await send("DELETE", url + "?version=1")).status).toBe(409);
    expect(JSON.parse((await send("GET", "/memories")).bodyText)).toMatchObject([
      { version: 2, content: "French" },
    ]);
    expect((await send("DELETE", url + "?version=2")).status).toBe(204);
    expect(JSON.parse((await send("GET", "/memories")).bodyText)).toEqual([]);
  });
  it("keeps the memory and procedure views translated and free of polling", () => {
    for (const name of ["MindMemory", "MindOperations"]) {
      const source = readFileSync(
        new URL("../components/" + name + ".vue", import.meta.url),
        "utf-8",
      );
      const { descriptor, errors } = parse(source);
      expect(errors).toEqual([]);
      expect(descriptor.template?.content).not.toMatch(/[\u4e00-\u9fff]/u);
      expect(source).not.toMatch(/setInterval|window\.confirm|window\.alert/);
    }
  });
});
