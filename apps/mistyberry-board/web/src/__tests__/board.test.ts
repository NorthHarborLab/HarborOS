import { readdirSync, readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import {
  setDesktopLocale,
  setDesktopTimeZone,
  type DesktopAppBackend,
  type DesktopAppBackendRequest,
} from "@mistyberry/desktop-sdk";
import { createSSRApp } from "vue";
import { renderToString } from "vue/server-renderer";
import { describe, expect, it, vi } from "vitest";
import { createBoardApi } from "../api";
import {
  MAX_IMAGE_BYTES,
  applyTaskReorder,
  clampSectionHeight,
  clampSectionWidth,
  computeDragDropOutcome,
  computeEdgeBezierPath,
  computeFallbackTaskWorldRect,
  computeFitViewport,
  computeFocusTaskViewport,
  computeSwimlaneTargetIndex,
  datetimeLocalInputToMs,
  filterTasks,
  findMagneticSwimlane,
  formatDurationBadge,
  formatTaskChipTime,
  getMcpActor,
  groupTasksBySection,
  isMcpProvenance,
  isTaskOverdue,
  msToDatetimeLocalInput,
  parseBoardIntent,
  resolveTaskSection,
  validateImageBytes,
} from "../boardDomain";
import BoardListView from "../components/BoardListView.vue";
import BoardWidgetView from "../components/BoardWidgetView.vue";
import SectionFormModal from "../components/SectionFormModal.vue";
import WhiteboardCanvas from "../components/WhiteboardCanvas.vue";
import { BOARD_MESSAGES, createBoardEnumDictionaries, t } from "../i18n";
import { createImageBlobCache } from "../imageBlobCache";
import { createBoardPreviewBackend, createSampleBlueprintPng } from "../previewMock";
import type { BoardSection, BoardTask } from "../types";

const srcRoot = resolve(fileURLToPath(new URL("..", import.meta.url)));
const webRoot = resolve(srcRoot, "..");

function walkSourceFiles(dir: string): string[] {
  const results: string[] = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.name === "__tests__") continue;
    const fullPath = join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...walkSourceFiles(fullPath));
    } else if (
      /\.(?:vue|ts|css)$/.test(entry.name) &&
      !/\.(?:test|spec|d)\.ts$/.test(entry.name)
    ) {
      results.push(fullPath);
    }
  }
  return results;
}

function createMockBackendBridge(nowMs = 1_760_000_000_000): DesktopAppBackend {
  const mock = createBoardPreviewBackend({ nowMs });
  const handler = mock.handlers["appBackend.request"]!;
  const request = async (input: DesktopAppBackendRequest) => {
    const res = await handler(input);
    const typed = res as {
      status: number;
      headers: Record<string, string>;
      bodyText: string;
      bodyBytes?: Uint8Array;
    };
    if (typed.status < 200 || typed.status >= 300) {
      const parsed = JSON.parse(typed.bodyText) as { code?: string; message?: string };
      throw Object.assign(new Error(parsed.message ?? "error"), {
        status: typed.status,
        code: parsed.code ?? "ERR",
      });
    }
    return {
      ...typed,
      json: <T>() => JSON.parse(typed.bodyText) as T,
      bytes: () => typed.bodyBytes ?? new TextEncoder().encode(typed.bodyText),
    };
  };

  return {
    request,
    requestBytes: async (pathOrInput, options) => {
      const req: DesktopAppBackendRequest =
        typeof pathOrInput === "string"
          ? {
              path: pathOrInput,
              method: options?.method ?? "GET",
              headers: options?.headers,
              body: options?.body,
              responseType: "bytes",
            }
          : { ...pathOrInput, responseType: "bytes" };
      const res = await request(req);
      return res.bytes();
    },
    getJson: async <T>(path: string) => (await request({ method: "GET", path })).json<T>(),
    postJson: async <T>(path: string, body?: unknown) =>
      (await request({ method: "POST", path, body })).json<T>(),
    putJson: async <T>(path: string, body?: unknown) =>
      (await request({ method: "PUT", path, body })).json<T>(),
    deleteJson: async <T>(path: string) =>
      (await request({ method: "DELETE", path })).json<T>(),
  } as DesktopAppBackend;
}

describe("Magnetic Swimlane Docking, Vertical targetIndex & Empty-Canvas Snap-Back", () => {
  const sections: BoardSection[] = [
    {
      sectionId: "sec-todo",
      workspaceId: "ws-1",
      name: "Todo",
      boundStatus: "todo",
      color: "neutral",
      x: 40,
      y: 52,
      width: 312,
      height: 560,
      sortOrder: 0,
      updatedAtMs: 1,
    },
    {
      sectionId: "sec-doing",
      workspaceId: "ws-1",
      name: "In Progress",
      boundStatus: "in_progress",
      color: "accent",
      x: 380,
      y: 52,
      width: 312,
      height: 560,
      sortOrder: 1,
      updatedAtMs: 1,
    },
    {
      sectionId: "sec-done",
      workspaceId: "ws-1",
      name: "Done",
      boundStatus: "done",
      color: "success",
      x: 720,
      y: 52,
      width: 312,
      height: 560,
      sortOrder: 2,
      updatedAtMs: 1,
    },
    {
      sectionId: "sec-freeform",
      workspaceId: "ws-1",
      name: "Ideas",
      boundStatus: null,
      color: "info",
      x: 1060,
      y: 52,
      width: 312,
      height: 560,
      sortOrder: 3,
      updatedAtMs: 1,
    },
  ];

  const sampleTasks = [
    {
      taskId: "t-todo-0",
      revision: 2,
      status: "todo" as const,
      sectionId: "sec-todo",
      sortOrder: 0,
      createdAtMs: 100,
    },
    {
      taskId: "t-todo-1",
      revision: 1,
      status: "todo" as const,
      sectionId: "sec-todo",
      sortOrder: 1,
      createdAtMs: 200,
    },
    {
      taskId: "t-doing-0",
      revision: 3,
      status: "in_progress" as const,
      sectionId: "sec-doing",
      sortOrder: 0,
      createdAtMs: 150,
    },
    {
      taskId: "t-doing-1",
      revision: 5,
      status: "in_progress" as const,
      sectionId: "sec-doing",
      sortOrder: 1,
      createdAtMs: 250,
    },
  ];

  it("automatically docks tasks with missing or unknown sectionId into matching status swimlane (never null)", () => {
    const orphanDoing = resolveTaskSection(
      { sectionId: null, status: "in_progress" },
      sections,
    );
    expect(orphanDoing?.sectionId).toBe("sec-doing");

    const unknownCancelled = resolveTaskSection(
      { sectionId: "sec-deleted", status: "cancelled" },
      sections,
    );
    expect(unknownCancelled?.sectionId).toBe("sec-todo");

    const grouped = groupTasksBySection(
      [
        ...sampleTasks,
        {
          taskId: "t-orphan",
          revision: 1,
          status: "done" as const,
          sectionId: null,
          sortOrder: 0,
          createdAtMs: 300,
        },
      ],
      sections,
    );
    expect(grouped.get("sec-done")?.map((item) => item.taskId)).toEqual(["t-orphan"]);
    expect(clampSectionWidth(180)).toBe(260);
    expect(clampSectionWidth(820)).toBe(560);
    expect(clampSectionHeight(120)).toBe(240);
  });

  it("magnetically snaps to swimlanes across inter-lane gaps and snaps back cleanly when dropped in empty canvas", () => {
    const dragged = sampleTasks[0]!;

    // Pointer between sec-todo (right=352) and sec-doing (left=380) closer to sec-doing (x=370)
    const gapHit = findMagneticSwimlane({ x: 370, y: 180 }, sections);
    expect(gapHit?.sectionId).toBe("sec-doing");

    // Pointer slightly to the left of sec-todo within 140px magnetic margin (x=-40, dx=80 <= 140)
    const leftMarginHit = findMagneticSwimlane({ x: -40, y: 200 }, sections);
    expect(leftMarginHit?.sectionId).toBe("sec-todo");

    // Pointer far out in empty canvas (x=1900, y=1200) -> findMagneticSwimlane is null,
    // and computeDragDropOutcome snaps back to original (sec-todo, index 0) — sectionId is NEVER null!
    expect(findMagneticSwimlane({ x: 1900, y: 1200 }, sections)).toBeNull();
    const snapBack = computeDragDropOutcome(
      dragged,
      { x: 1900, y: 1200 },
      sections,
      sampleTasks,
    );
    expect(snapBack.snappedBack).toBe(true);
    expect(snapBack.nextSectionId).toBe("sec-todo");
    expect(snapBack.nextSectionId).not.toBeNull();
    expect(snapBack.targetIndex).toBe(0);
    expect(snapBack.statusWillChange).toBe(false);
    expect(snapBack.putPayload.sectionId).toBe("sec-todo");
    expect(snapBack.putPayload.targetIndex).toBe(0);
  });

  it("computes vertical targetIndex (top, middle, bottom) and cross-swimlane status auto-transition", () => {
    // Fallback card rects in sec-doing (y=52):
    // index 0: y = 52 + 54 = 106, height = 136 -> midpoint = 174
    // index 1: y = 52 + 54 + 148 = 254, height = 136 -> midpoint = 322
    const rect0 = computeFallbackTaskWorldRect(sections[1]!, 0);
    const rect1 = computeFallbackTaskWorldRect(sections[1]!, 1);
    expect(rect0).toEqual({ x: 392, y: 106, width: 288, height: 136 });
    expect(computeSwimlaneTargetIndex(120, [rect0, rect1])).toBe(0); // Top
    expect(computeSwimlaneTargetIndex(220, [rect0, rect1])).toBe(1); // Middle
    expect(computeSwimlaneTargetIndex(410, [rect0, rect1])).toBe(2); // Bottom

    const draggedTodo = sampleTasks[0]!;

    // Cross-swimlane drop into middle of In Progress (y=220, between midpoints 174 and 322)
    const intoDoingMiddle = computeDragDropOutcome(
      draggedTodo,
      { x: 460, y: 220 },
      sections,
      sampleTasks,
    );
    expect(intoDoingMiddle.snappedBack).toBe(false);
    expect(intoDoingMiddle.targetSection.sectionId).toBe("sec-doing");
    expect(intoDoingMiddle.targetIndex).toBe(1);
    expect(intoDoingMiddle.statusWillChange).toBe(true);
    expect(intoDoingMiddle.previewStatus).toBe("in_progress");
    expect(intoDoingMiddle.nextStatus).toBe("in_progress");
    expect(intoDoingMiddle.putPayload).toEqual({
      expectedRevision: 2,
      sectionId: "sec-doing",
      updateSectionId: true,
      targetIndex: 1,
      sortOrder: 1,
      status: "in_progress",
    });

    // Cross-swimlane drop into bottom of In Progress (y=420 > midpoint 322)
    const intoDoingBottom = computeDragDropOutcome(
      draggedTodo,
      { x: 460, y: 420 },
      sections,
      sampleTasks,
    );
    expect(intoDoingBottom.targetIndex).toBe(2);

    // Intra-swimlane vertical reorder: drag t-todo-0 downward past t-todo-1's midpoint (322),
    // even while wiggling horizontally ±60px inside sec-todo!
    const intraReorderDown = computeDragDropOutcome(
      draggedTodo,
      { x: 196 + 60, y: 360 },
      sections,
      sampleTasks,
    );
    expect(intraReorderDown.targetSection.sectionId).toBe("sec-todo");
    expect(intraReorderDown.targetIndex).toBe(1);
    expect(intraReorderDown.statusWillChange).toBe(false);
    expect(intraReorderDown.previewStatus).toBeNull();

    // Unbound freeform swimlane preserves task status
    const intoFreeform = computeDragDropOutcome(
      draggedTodo,
      { x: 1120, y: 150 },
      sections,
      sampleTasks,
    );
    expect(intoFreeform.targetSection.sectionId).toBe("sec-freeform");
    expect(intoFreeform.targetIndex).toBe(0);
    expect(intoFreeform.statusWillChange).toBe(false);
    expect(intoFreeform.nextStatus).toBe("todo");
  });

  it("reorders vertically, transitions status & completedAtMs, and forbids deleting the last swimlane via API", async () => {
    const api = createBoardApi(createMockBackendBridge());
    const snap = await api.getWorkspaceSnapshot("ws-inbox");
    const todoBefore = snap.tasks
      .filter((t) => t.sectionId === "sec-todo")
      .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0));
    expect(todoBefore.map((t) => t.taskId)).toEqual([
      "task-mcp-audit",
      "task-sqlite-reminder",
    ]);
    const siblingRevisionBefore = todoBefore[1]!.revision;

    // Intra-swimlane reorder: move task-mcp-audit from index 0 to index 1
    const reorderedRes = await api.updateTask("task-mcp-audit", {
      expectedRevision: todoBefore[0]!.revision,
      sectionId: "sec-todo",
      updateSectionId: true,
      targetIndex: 1,
      sortOrder: 1,
      status: "todo",
    });
    expect(reorderedRes.task.sortOrder).toBe(1);

    const snapAfterIntra = await api.getWorkspaceSnapshot("ws-inbox");
    const todoAfter = snapAfterIntra.tasks
      .filter((t) => t.sectionId === "sec-todo")
      .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0));
    expect(todoAfter.map((t) => t.taskId)).toEqual([
      "task-sqlite-reminder",
      "task-mcp-audit",
    ]);
    // Sibling revision preserved untouched during passive sortOrder compaction
    expect(todoAfter[0]!.revision).toBe(siblingRevisionBefore);

    // Cross-swimlane drop into Done swimlane at top slot (targetIndex = 0)
    const auditTask = todoAfter[1]!;
    const dropToDone = computeDragDropOutcome(
      auditTask,
      { x: 1120, y: 95 },
      snapAfterIntra.sections,
      snapAfterIntra.tasks,
    );
    expect(dropToDone.nextStatus).toBe("done");
    expect(dropToDone.targetIndex).toBe(0);

    const doneRes = await api.updateTask(auditTask.taskId, dropToDone.putPayload);
    expect(doneRes.task.status).toBe("done");
    expect(doneRes.task.sectionId).toBe("sec-done");
    expect(doneRes.task.sortOrder).toBe(0);
    expect(doneRes.task.completedAtMs).not.toBeNull();

    // Pure applyTaskReorder helper also preserves sibling revisions
    const localReordered = applyTaskReorder(
      snapAfterIntra.tasks,
      "task-sqlite-reminder",
      snapAfterIntra.sections[1]!,
      0,
      snapAfterIntra.sections,
    );
    const movedLocal = localReordered.find((t) => t.taskId === "task-sqlite-reminder")!;
    expect(movedLocal.sectionId).toBe("sec-doing");
    expect(movedLocal.status).toBe("in_progress");
    expect(movedLocal.sortOrder).toBe(0);

    // Deleting swimlanes migrates tasks to remaining swimlanes and rejects deleting the last swimlane
    await api.deleteSection("sec-blocked");
    await api.deleteSection("sec-done");
    await api.deleteSection("sec-doing");
    const singleLaneSnap = await api.getWorkspaceSnapshot("ws-inbox");
    expect(singleLaneSnap.sections).toHaveLength(1);
    expect(singleLaneSnap.tasks.every((t) => t.sectionId === "sec-todo")).toBe(true);
    await expect(api.deleteSection("sec-todo")).rejects.toMatchObject({
      status: 400,
      code: "cannot_delete_last_section",
    });
  });

  it("computes viewport fitting, focus-task centering, and cubic-bezier edge geometry", () => {
    const fit = computeFitViewport(1200, 800, sections, [], []);
    expect(fit.zoom).toBeGreaterThanOrEqual(0.4);
    expect(fit.zoom).toBeLessThanOrEqual(1.05);

    const focused = computeFocusTaskViewport(
      { x: 400, y: 200, width: 280, height: 180 },
      1000,
      700,
      1,
    );
    expect(focused.panX).toBe(1000 / 2 - 540);
    expect(focused.panY).toBe(700 / 2 - 290);

    const bezier = computeEdgeBezierPath(
      { x: 60, y: 120, width: 280, height: 180 },
      { x: 420, y: 160, width: 280, height: 180 },
    );
    expect(bezier.d).toMatch(/^M 340 210 C /);
    expect(bezier.toX).toBe(420);
  });
});

describe("Docked Swimlane DOM Architecture & Zero Task Resize Handles", () => {
  it("renders every task card inside .swimlane-tasks-list with width: 100%, auto-stretching swimlanes, and zero task resize handles", async () => {
    const now = 1_760_000_000_000;
    const api = createBoardApi(createMockBackendBridge(now));
    const snap = await api.getWorkspaceSnapshot("ws-inbox");
    const dictionaries = createBoardEnumDictionaries();
    const imageCache = createImageBlobCache(async () => new Uint8Array(0));

    // Inject an orphan task (sectionId: null) to verify WhiteboardCanvas still docks it inside a swimlane
    const tasksWithFallback: BoardTask[] = [
      ...snap.tasks,
      {
        ...snap.tasks[0]!,
        taskId: "task-fallback-dock",
        title: "Fallback Docked Task",
        sectionId: null,
        status: "in_progress",
        sortOrder: 9,
      },
    ];

    const html = await renderToString(
      createSSRApp(WhiteboardCanvas, {
        sections: snap.sections,
        tasks: tasksWithFallback,
        allTasksCount: tasksWithFallback.length,
        notes: snap.notes,
        edges: snap.edges,
        imageCache,
        dictionaries: dictionaries.value,
        viewport: { panX: 24, panY: 16, zoom: 1 },
        focusedTaskId: null,
        linkMode: false,
        linkKind: "depends_on",
        linkSourceTaskId: null,
        nowMs: now,
      }),
    );

    // Every task card including fallback orphan task is rendered inside .swimlane-tasks-list
    expect(html).toContain('data-testid="swimlane-tasks-list"');
    expect(html).toContain('data-task-id="task-fallback-dock"');
    const cardTags = Array.from(html.matchAll(/<article[^>]*class="[^"]*\bwb-task-card\b[^"]*"[^>]*>/g));
    expect(cardTags).toHaveLength(tasksWithFallback.length);
    for (const [cardOpenTag] of cardTags) {
      // Docked cards NEVER carry inline free-floating translate3d(x, y) styles
      expect(cardOpenTag).not.toContain("translate3d(");
    }

    // Extract each .wb-task-card block and verify zero resize handles exist inside task cards
    const cardBlocks = Array.from(
      html.matchAll(/<article[^>]*class="[^"]*\bwb-task-card\b[\s\S]*?<\/article>/g),
      (m) => m[0],
    );
    expect(cardBlocks).toHaveLength(tasksWithFallback.length);
    for (const block of cardBlocks) {
      expect(block).not.toMatch(/resize/i);
    }

    // SVG dependency edges still render cubic-bezier curves via pure fallback card geometry in SSR
    expect(html).toContain("wb-edge-path");
    expect(html).toMatch(/d="M \d+ \d+ C \d+ \d+, \d+ \d+, \d+ \d+"/);

    // Verify CSS rules on WhiteboardCanvas.vue enforce width: 100% on .wb-task-card & .swimlane-tasks-list and height: auto on .wb-swimlane
    const canvasVueSource = readFileSync(
      join(srcRoot, "components", "WhiteboardCanvas.vue"),
      "utf8",
    );
    expect(canvasVueSource).toMatch(/\.wb-swimlane\s*\{[\s\S]*?height:\s*auto;/);
    expect(canvasVueSource).toMatch(
      /\.swimlane-tasks-list\s*\{[\s\S]*?display:\s*flex;[\s\S]*?flex-direction:\s*column;[\s\S]*?width:\s*100%;/,
    );
    expect(canvasVueSource).toMatch(/\.wb-task-card\s*\{[\s\S]*?width:\s*100%;/);

    // TaskFormModal requires a swimlane (zero <option value=""> unassigned option)
    const taskModalSource = readFileSync(
      join(srcRoot, "components", "TaskFormModal.vue"),
      "utf8",
    );
    expect(taskModalSource).not.toContain('unassignedLane');

    // SectionFormModal disables delete button when only 1 swimlane remains
    const sectionModalHtml = await renderToString(
      createSSRApp(SectionFormModal, {
        open: true,
        section: snap.sections[0]!,
        canDelete: false,
      }),
    );
    expect(sectionModalHtml).toMatch(/data-testid="delete-section-btn"[^>]*disabled/);

    imageCache.dispose();
  });
});

describe("Image Magic-Byte Validation, Upload & Blob ObjectURL Lifecycle Cleanup", () => {
  it("accepts real PNG/JPEG/GIF/WebP magic bytes and rejects empty, >8MiB, and fake SVG/HTML bytes", () => {
    const png = createSampleBlueprintPng(64, 32);
    expect(validateImageBytes(png)).toEqual({ ok: true, detectedMime: "image/png" });

    const jpeg = new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10, 0x4a, 0x46]);
    expect(validateImageBytes(jpeg)).toEqual({ ok: true, detectedMime: "image/jpeg" });

    const gif = new TextEncoder().encode("GIF89a\x01\x00\x01\x00");
    expect(validateImageBytes(gif)).toEqual({ ok: true, detectedMime: "image/gif" });

    const webp = new Uint8Array([
      0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50,
    ]);
    expect(validateImageBytes(webp)).toEqual({ ok: true, detectedMime: "image/webp" });

    const fakeSvg = new TextEncoder().encode('<svg xmlns="http://www.w3.org/2000/svg"></svg>');
    expect(validateImageBytes(fakeSvg)).toEqual({
      ok: false,
      reason: "image_invalid_format",
    });

    expect(validateImageBytes(new Uint8Array(0))).toEqual({
      ok: false,
      reason: "image_empty",
    });

    const oversized = new Uint8Array(MAX_IMAGE_BYTES + 1);
    oversized.set([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a], 0);
    expect(validateImageBytes(oversized)).toEqual({
      ok: false,
      reason: "image_too_large",
    });
  });

  it("caches Blob ObjectURLs, deduplicates concurrent fetches, and revokes URLs on evict/prune/dispose", async () => {
    let seq = 0;
    const createdUrls: string[] = [];
    const revokedUrls: string[] = [];
    const fetchBytes = vi.fn(async (imageId: string) => {
      await Promise.resolve();
      return new TextEncoder().encode(`bytes-${imageId}`);
    });

    const cache = createImageBlobCache(fetchBytes, {
      createObjectURL: () => {
        const url = `blob:mistyberry-test/${++seq}`;
        createdUrls.push(url);
        return url;
      },
      revokeObjectURL: (url) => {
        revokedUrls.push(url);
      },
    });

    const [u1, u2] = await Promise.all([
      cache.ensureLoaded({ imageId: "img-a", mimeType: "image/png" }),
      cache.ensureLoaded({ imageId: "img-a", mimeType: "image/png" }),
    ]);
    expect(u1).toBe("blob:mistyberry-test/1");
    expect(u2).toBe("blob:mistyberry-test/1");
    expect(fetchBytes).toHaveBeenCalledTimes(1);

    await cache.ensureLoaded({ imageId: "img-b", mimeType: "image/png" });
    await cache.ensureLoaded({ imageId: "img-c", mimeType: "image/png" });
    expect(createdUrls).toHaveLength(3);

    cache.prune(["img-b"]);
    expect(revokedUrls).toEqual(["blob:mistyberry-test/1", "blob:mistyberry-test/3"]);
    expect(cache.getUrl("img-b")).toBe("blob:mistyberry-test/2");

    cache.dispose();
    expect(revokedUrls).toEqual([
      "blob:mistyberry-test/1",
      "blob:mistyberry-test/3",
      "blob:mistyberry-test/2",
    ]);
    expect(cache.urls.value).toEqual({});
  });

  it("uploads, fetches, and deletes binary task images through BoardApi", async () => {
    const api = createBoardApi(createMockBackendBridge());
    const png = createSampleBlueprintPng(48, 32);
    const uploaded = await api.uploadTaskImage(
      "task-mcp-audit",
      "arch.png",
      "image/png",
      png,
      "Diagram",
    );
    expect(uploaded.image.fileName).toBe("arch.png");
    expect(uploaded.image.mimeType).toBe("image/png");

    const downloaded = await api.fetchImageBytes(uploaded.image.imageId);
    expect(downloaded.byteLength).toBe(png.byteLength);

    const deleted = await api.deleteTaskImage("task-mcp-audit", uploaded.image.imageId);
    expect(deleted.deleted).toBe(true);
  });
});

describe("Time Formatting, Timezone Conversion, Overdue Detection & List Filtering", () => {
  const refNow = Date.UTC(2026, 11, 29, 12, 0, 0);

  it("detects overdue active tasks while excluding done and cancelled tasks", () => {
    expect(isTaskOverdue({ dueAtMs: refNow - 60_000, status: "todo" }, refNow)).toBe(true);
    expect(isTaskOverdue({ dueAtMs: refNow - 60_000, status: "in_progress" }, refNow)).toBe(true);
    expect(isTaskOverdue({ dueAtMs: refNow - 60_000, status: "done" }, refNow)).toBe(false);
    expect(isTaskOverdue({ dueAtMs: refNow - 60_000, status: "cancelled" }, refNow)).toBe(false);
    expect(isTaskOverdue({ dueAtMs: refNow + 60_000, status: "todo" }, refNow)).toBe(false);
  });

  it("formats task chip times and datetime-local inputs across desktop locales and time zones", () => {
    const sampleUtcMs = Date.UTC(2026, 5, 15, 6, 30, 0);
    const shanghaiLocal = msToDatetimeLocalInput(sampleUtcMs, "Asia/Shanghai");
    const utcLocal = msToDatetimeLocalInput(sampleUtcMs, "UTC");
    expect(shanghaiLocal).toBe("2026-06-15T14:30");
    expect(utcLocal).toBe("2026-06-15T06:30");
    expect(datetimeLocalInputToMs(shanghaiLocal, "Asia/Shanghai")).toBe(sampleUtcMs);
    expect(datetimeLocalInputToMs(utcLocal, "UTC")).toBe(sampleUtcMs);

    const zhChip = formatTaskChipTime(sampleUtcMs, "zh-CN", "Asia/Shanghai");
    const enChip = formatTaskChipTime(sampleUtcMs, "en-US", "UTC");
    expect(zhChip).toContain("14:30");
    expect(enChip).toContain("06:30");

    expect(formatDurationBadge(45, "zh-CN")).toBe("45m");
    expect(formatDurationBadge(90, "en-US")).toBe("1h 30m");
  });

  it("filters tasks by keyword, status, priority, and overdue flag, and parses intents", async () => {
    const api = createBoardApi(createMockBackendBridge(refNow));
    const snap = await api.getWorkspaceSnapshot("ws-inbox");

    const overdueTasks = filterTasks(snap.tasks, { overdueOnly: true, nowMs: refNow });
    expect(overdueTasks.map((t) => t.taskId)).toEqual(["task-mcp-audit"]);
    expect(isMcpProvenance(overdueTasks[0]!)).toBe(true);
    expect(getMcpActor(overdueTasks[0]!)).toBe("mcp:mistyberry-agent");

    const searchHits = filterTasks(snap.tasks, { query: "cubic-bezier" });
    expect(searchHits.map((t) => t.taskId)).toEqual(["task-fluent-canvas"]);

    const urgentOnly = filterTasks(snap.tasks, { priority: "urgent" });
    expect(urgentOnly).toHaveLength(1);

    expect(
      parseBoardIntent({
        appId: "mistyberry-board",
        intent: "focus-task",
        payload: { workspaceId: "ws-inbox", taskId: "task-fluent-canvas" },
      }),
    ).toEqual({
      kind: "focus-task",
      workspaceId: "ws-inbox",
      taskId: "task-fluent-canvas",
    });

    expect(parseBoardIntent({ intent: "open-workspace", workspaceId: "ws-release" })).toEqual({
      kind: "open-workspace",
      workspaceId: "ws-release",
    });
  });
});

describe("Desktop Widget, List View & Bilingual (zh-CN / en-US) Rendering", () => {
  it("maintains complete zh-CN and en-US entries for every translation key", () => {
    const keys = Object.keys(BOARD_MESSAGES) as Array<keyof typeof BOARD_MESSAGES>;
    expect(keys.length).toBeGreaterThan(100);
    for (const key of keys) {
      expect(BOARD_MESSAGES[key]["zh-CN"].trim().length, `${key} zh-CN`).toBeGreaterThan(0);
      expect(BOARD_MESSAGES[key]["en-US"].trim().length, `${key} en-US`).toBeGreaterThan(0);
    }
  });

  it("renders BoardWidgetView and BoardListView cleanly in both zh-CN and en-US", async () => {
    const now = 1_760_000_000_000;
    const api = createBoardApi(createMockBackendBridge(now));
    const summary = await api.getWidgetSummary();
    const snap = await api.getWorkspaceSnapshot("ws-inbox");
    const dictionaries = createBoardEnumDictionaries();

    setDesktopTimeZone("Asia/Shanghai");
    setDesktopLocale("zh-CN");
    expect(t("viewWhiteboard")).toBe("白板视图");

    const widgetZh = await renderToString(
      createSSRApp(BoardWidgetView, {
        summary,
        state: "ready",
        nowMs: now,
      }),
    );
    expect(widgetZh).toContain("个人白板焦点");
    expect(widgetZh).toContain("待办");
    expect(widgetZh).toContain("已逾期");
    expect(widgetZh).toContain("MCP");

    const listZh = await renderToString(
      createSSRApp(BoardListView, {
        tasks: snap.tasks as BoardTask[],
        totalCount: snap.tasks.length,
        sections: snap.sections,
        dictionaries: dictionaries.value,
        nowMs: now,
      }),
    );
    expect(listZh).toContain("定位白板");
    expect(listZh).toContain("table-row-actions");

    setDesktopLocale("en-US");
    expect(t("viewWhiteboard")).toBe("Whiteboard");

    const widgetEn = await renderToString(
      createSSRApp(BoardWidgetView, {
        summary,
        state: "ready",
        nowMs: now,
      }),
    );
    expect(widgetEn).toContain("Board Focus");
    expect(widgetEn).toContain("Overdue");
    expect(widgetEn).not.toContain("个人白板焦点");

    const listEn = await renderToString(
      createSSRApp(BoardListView, {
        tasks: snap.tasks as BoardTask[],
        totalCount: snap.tasks.length,
        sections: snap.sections,
        dictionaries: dictionaries.value,
        nowMs: now,
      }),
    );
    expect(listEn).toContain("Locate");
    expect(listEn).toContain("Swimlane");

    setDesktopLocale("zh-CN");
  });

  it("passes clean path and structured query to backend.streamSse for kernel _stream-ticket compatibility", async () => {
    const streamSse = vi.fn(async function* () {
      yield {
        event: "board-updated",
        data: { workspaceId: "ws-inbox", kind: "task.updated" },
      };
    });
    const mockBackend = {
      ...createMockBackendBridge(),
      streamSse,
    } as unknown as DesktopAppBackend;
    const api = createBoardApi(mockBackend);
    const controller = new AbortController();

    const received: unknown[] = [];
    for await (const frame of api.streamWorkspaceEvents("ws-inbox", controller.signal)) {
      received.push(frame);
    }

    expect(received).toHaveLength(1);
    expect(streamSse).toHaveBeenCalledTimes(1);
    const [calledPath, calledOptions] = streamSse.mock.calls[0] as unknown as [
      string,
      { query?: Record<string, unknown>; signal?: AbortSignal; parse?: (raw: string) => unknown },
    ];
    expect(calledPath).toBe("/events/stream");
    expect(calledPath).not.toContain("?");
    expect(calledOptions.query).toEqual({ workspaceId: "ws-inbox" });
    expect(calledOptions.signal).toBe(controller.signal);
    expect(calledOptions.parse?.('{"workspaceId":"ws-inbox","kind":"note.created"}')).toEqual({
      workspaceId: "ws-inbox",
      kind: "note.created",
    });
    expect(calledOptions.parse?.("invalid-json")).toEqual({ workspaceId: "ws-inbox" });
  });
});

describe("Fluent UI Design System, Package Icon & Non-Secure HTTP Compliance", () => {
  it("keeps public/icon.svg as a crisp 64x64 flat geometric SVG with zero gradients, filters, or strokes", () => {
    const svg = readFileSync(join(webRoot, "public", "icon.svg"), "utf8");
    expect(svg).toContain('viewBox="0 0 64 64"');
    expect(svg).not.toMatch(/linearGradient|radialGradient|<filter\b|\bstroke=/i);
  });

  it("enforces zero <h1>, FeedbackToast, .banner, hardcoded CSS colors, crypto.randomUUID, or navigator.clipboard", () => {
    const files = walkSourceFiles(srcRoot);
    expect(files.length).toBeGreaterThanOrEqual(12);
    for (const file of files) {
      const text = readFileSync(file, "utf8");
      expect(text, file).not.toMatch(/<h1\b/i);
      expect(text, file).not.toMatch(/\bFeedbackToast\b/);
      expect(text, file).not.toMatch(/\buseToastFeedback\b/);
      expect(text, file).not.toMatch(/\bwindow\.(?:alert|confirm|prompt)\b/);
      expect(text, file).not.toMatch(/class=["'][^"']*\b(?:banner|alert)\b/i);
      expect(text, file).not.toMatch(/crypto\.randomUUID/);
      expect(text, file).not.toMatch(/navigator\.clipboard/);
      if (file.endsWith(".css") || file.endsWith(".vue")) {
        const styleBlocks = file.endsWith(".css")
          ? [text]
          : Array.from(text.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gi), (m) => m[1]!);
        for (const style of styleBlocks) {
          expect(style, `${file} style`).not.toMatch(/#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(/);
        }
      }
    }
  });
});
