import {
  createFallbackUuid,
  type DesktopAppBackendResponse,
  type DesktopAppBackendWireRequest,
  type DesktopMethod,
} from "@mistyberry/desktop-sdk";
import {
  DEFAULT_TASK_HEIGHT,
  DEFAULT_TASK_WIDTH,
  applyTaskReorder,
  clampSectionHeight,
  clampSectionWidth,
  computeFallbackTaskWorldRect,
  groupTasksBySection,
  isTaskOverdue,
  resolveTaskSection,
  validateImageBytes,
} from "./boardDomain";
import type {
  BoardEdge,
  BoardSection,
  BoardTask,
  BoardWorkspace,
  ChecklistItem,
  EdgeKind,
  SectionColor,
  StickyNote,
  TaskImage,
  TaskPriority,
  TaskStatus,
} from "./types";

function crc32(bytes: Uint8Array): number {
  let c = 0xffffffff;
  for (let i = 0; i < bytes.byteLength; i += 1) {
    c ^= bytes[i]!;
    for (let k = 0; k < 8; k += 1) {
      c = (c & 1) !== 0 ? (c >>> 1) ^ 0xedb88320 : c >>> 1;
    }
  }
  return (c ^ 0xffffffff) >>> 0;
}

function adler32(bytes: Uint8Array): number {
  let a = 1;
  let b = 0;
  for (let i = 0; i < bytes.byteLength; i += 1) {
    a = (a + bytes[i]!) % 65521;
    b = (b + a) % 65521;
  }
  return ((b << 16) | a) >>> 0;
}

function u32be(value: number): Uint8Array {
  return new Uint8Array([
    (value >>> 24) & 0xff,
    (value >>> 16) & 0xff,
    (value >>> 8) & 0xff,
    value & 0xff,
  ]);
}

function pngChunk(typeAscii: string, data: Uint8Array): Uint8Array {
  const typeBytes = new TextEncoder().encode(typeAscii);
  const crcBuf = new Uint8Array(typeBytes.byteLength + data.byteLength);
  crcBuf.set(typeBytes, 0);
  crcBuf.set(data, typeBytes.byteLength);
  const out = new Uint8Array(4 + typeBytes.byteLength + data.byteLength + 4);
  out.set(u32be(data.byteLength), 0);
  out.set(typeBytes, 4);
  out.set(data, 8);
  out.set(u32be(crc32(crcBuf)), 8 + data.byteLength);
  return out;
}

/**
 * Generates a crisp valid uncompressed RGBA PNG diagram (whiteboard swimlane blueprint preview)
 * with zero external dependencies so standalone preview & tests display a real raster cover image.
 */
export function createSampleBlueprintPng(width = 240, height = 112): Uint8Array {
  const rawScanlines = new Uint8Array(height * (1 + width * 4));
  let offset = 0;
  for (let y = 0; y < height; y += 1) {
    rawScanlines[offset] = 0;
    offset += 1;
    for (let x = 0; x < width; x += 1) {
      // Soft Fluent blueprint background
      let r = 232;
      let g = 244;
      let b = 254;
      // Dot grid
      if (x % 16 === 8 && y % 16 === 8) {
        r = 186;
        g = 216;
        b = 245;
      }
      // Left swimlane card block
      const inLeftLane = x >= 18 && x <= 84 && y >= 16 && y <= 96;
      const inMidLane = x >= 96 && x <= 162 && y >= 16 && y <= 96;
      const inRightLane = x >= 174 && x <= 224 && y >= 16 && y <= 96;
      if (inLeftLane || inMidLane || inRightLane) {
        r = 255;
        g = 255;
        b = 255;
      }
      // Header accent bars inside lanes
      if (x >= 24 && x <= 78 && y >= 22 && y <= 30) {
        r = 0;
        g = 103;
        b = 192;
      } else if (x >= 102 && x <= 156 && y >= 22 && y <= 30) {
        r = 92;
        g = 198;
        b = 255;
      } else if (x >= 180 && x <= 218 && y >= 22 && y <= 30) {
        r = 15;
        g = 123;
        b = 15;
      }
      // Task cards inside lanes
      if (
        (x >= 24 && x <= 78 && y >= 38 && y <= 60) ||
        (x >= 24 && x <= 78 && y >= 66 && y <= 88) ||
        (x >= 102 && x <= 156 && y >= 42 && y <= 76) ||
        (x >= 180 && x <= 218 && y >= 40 && y <= 68)
      ) {
        r = 220;
        g = 238;
        b = 252;
      }
      // Flow connector beam across lanes
      if (x >= 78 && x <= 104 && y >= 51 && y <= 55) {
        r = 0;
        g = 103;
        b = 192;
      }
      if (x >= 156 && x <= 182 && y >= 55 && y <= 59) {
        r = 15;
        g = 123;
        b = 15;
      }
      rawScanlines[offset] = r;
      rawScanlines[offset + 1] = g;
      rawScanlines[offset + 2] = b;
      rawScanlines[offset + 3] = 255;
      offset += 4;
    }
  }

  // Wrap raw scanlines in valid zlib uncompressed DEFLATE blocks (max 65535 bytes/block)
  const blocks: Uint8Array[] = [new Uint8Array([0x78, 0x01])];
  let pos = 0;
  while (pos < rawScanlines.byteLength) {
    const chunkLen = Math.min(65535, rawScanlines.byteLength - pos);
    const isFinal = pos + chunkLen >= rawScanlines.byteLength ? 1 : 0;
    const nlen = chunkLen ^ 0xffff;
    const header = new Uint8Array([
      isFinal,
      chunkLen & 0xff,
      (chunkLen >>> 8) & 0xff,
      nlen & 0xff,
      (nlen >>> 8) & 0xff,
    ]);
    blocks.push(header, rawScanlines.subarray(pos, pos + chunkLen));
    pos += chunkLen;
  }
  blocks.push(u32be(adler32(rawScanlines)));

  const totalZlib = blocks.reduce((acc, b) => acc + b.byteLength, 0);
  const zlibData = new Uint8Array(totalZlib);
  let zCursor = 0;
  for (const b of blocks) {
    zlibData.set(b, zCursor);
    zCursor += b.byteLength;
  }

  const ihdr = new Uint8Array(13);
  ihdr.set(u32be(width), 0);
  ihdr.set(u32be(height), 4);
  ihdr[8] = 8; // bit depth
  ihdr[9] = 6; // RGBA
  ihdr[10] = 0;
  ihdr[11] = 0;
  ihdr[12] = 0;

  const signature = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
  const cIhdr = pngChunk("IHDR", ihdr);
  const cIdat = pngChunk("IDAT", zlibData);
  const cIend = pngChunk("IEND", new Uint8Array(0));

  const png = new Uint8Array(
    signature.byteLength + cIhdr.byteLength + cIdat.byteLength + cIend.byteLength,
  );
  let pCursor = 0;
  for (const part of [signature, cIhdr, cIdat, cIend]) {
    png.set(part, pCursor);
    pCursor += part.byteLength;
  }
  return png;
}

function jsonResponse(status: number, payload: unknown): DesktopAppBackendResponse {
  return {
    status,
    headers: { "content-type": "application/json" },
    bodyText: JSON.stringify(payload),
  };
}

function createDefaultSections(workspaceId: string, nowMs: number): BoardSection[] {
  return [
    {
      sectionId: `${workspaceId}-sec-todo`,
      workspaceId,
      name: "Todo",
      boundStatus: "todo",
      color: "neutral",
      x: 40,
      y: 52,
      width: 312,
      height: 580,
      sortOrder: 0,
      updatedAtMs: nowMs,
    },
    {
      sectionId: `${workspaceId}-sec-doing`,
      workspaceId,
      name: "In Progress",
      boundStatus: "in_progress",
      color: "accent",
      x: 380,
      y: 52,
      width: 312,
      height: 580,
      sortOrder: 1,
      updatedAtMs: nowMs,
    },
    {
      sectionId: `${workspaceId}-sec-blocked`,
      workspaceId,
      name: "Blocked",
      boundStatus: "blocked",
      color: "warning",
      x: 720,
      y: 52,
      width: 312,
      height: 580,
      sortOrder: 2,
      updatedAtMs: nowMs,
    },
    {
      sectionId: `${workspaceId}-sec-done`,
      workspaceId,
      name: "Done",
      boundStatus: "done",
      color: "success",
      x: 1060,
      y: 52,
      width: 312,
      height: 580,
      sortOrder: 3,
      updatedAtMs: nowMs,
    },
  ];
}

export interface BoardPreviewControl {
  handlers: Partial<Record<DesktopMethod, (params: unknown) => unknown | Promise<unknown>>>;
  onIntentDispatched?: (envelope: { appId: string; intent: string; payload?: unknown }) => void;
  installSseFetchShim(): () => void;
}

export function createBoardPreviewBackend(options?: {
  nowMs?: number;
  onOpenWindowFromWidget?: (params: Record<string, unknown>) => void;
}): BoardPreviewControl {
  const baseNow = options?.nowMs ?? Date.now();
  const imageBytesById = new Map<string, { mimeType: string; bytes: Uint8Array }>();
  const samplePng = createSampleBlueprintPng(240, 112);
  const sampleImageId = "img01blueprint000000000000000001";
  imageBytesById.set(sampleImageId, { mimeType: "image/png", bytes: samplePng });

  const workspaces: BoardWorkspace[] = [
    {
      workspaceId: "ws-inbox",
      name: "MistyBerry R&D Inbox",
      description:
        "Personal engineering inbox for MistyBerry architecture tasks, kernel MCP planning, and daily Mind handoffs.",
      status: "active",
      isDefault: true,
      tags: ["inbox", "mistyberry-os", "mcp"],
      linkedPath: "/srv/workspace/MistyBerry",
      linkedUrl: "https://mistyberry.example/docs/architecture",
      activeTaskCount: 4,
      revision: 1,
      createdBy: "user",
      updatedBy: "user",
      createdAtMs: baseNow - 86_400_000 * 3,
      updatedAtMs: baseNow - 600_000,
    },
    {
      workspaceId: "ws-release",
      name: "v1.3 Cleanroom Release",
      description:
        "Forge airgapped bwrap verification, ECDSA P-256 package signing, and Kiosk rollout checklist.",
      status: "active",
      isDefault: false,
      tags: ["release", "forge", "signing"],
      linkedPath: "/srv/workspace/MistyBerry/scripts/verify",
      linkedUrl: null,
      activeTaskCount: 2,
      revision: 1,
      createdBy: "mcp:mistyberry-agent",
      updatedBy: "mcp:mistyberry-agent",
      createdAtMs: baseNow - 86_400_000 * 2,
      updatedAtMs: baseNow - 1_800_000,
    },
  ];

  const sectionsByWs = new Map<string, BoardSection[]>();
  const inboxSections: BoardSection[] = [
    {
      sectionId: "sec-todo",
      workspaceId: "ws-inbox",
      name: "待办 / Todo",
      boundStatus: "todo",
      color: "neutral",
      x: 40,
      y: 52,
      width: 312,
      height: 620,
      sortOrder: 0,
      updatedAtMs: baseNow,
    },
    {
      sectionId: "sec-doing",
      workspaceId: "ws-inbox",
      name: "进行中 / In Progress",
      boundStatus: "in_progress",
      color: "accent",
      x: 380,
      y: 52,
      width: 312,
      height: 620,
      sortOrder: 1,
      updatedAtMs: baseNow,
    },
    {
      sectionId: "sec-blocked",
      workspaceId: "ws-inbox",
      name: "已阻塞 / Blocked",
      boundStatus: "blocked",
      color: "warning",
      x: 720,
      y: 52,
      width: 312,
      height: 620,
      sortOrder: 2,
      updatedAtMs: baseNow,
    },
    {
      sectionId: "sec-done",
      workspaceId: "ws-inbox",
      name: "已完成 / Done",
      boundStatus: "done",
      color: "success",
      x: 1060,
      y: 52,
      width: 312,
      height: 620,
      sortOrder: 3,
      updatedAtMs: baseNow,
    },
  ];
  sectionsByWs.set("ws-inbox", inboxSections);
  sectionsByWs.set("ws-release", createDefaultSections("ws-release", baseNow));

  const tasksByWs = new Map<string, BoardTask[]>();
  tasksByWs.set("ws-inbox", [
    {
      taskId: "task-mcp-audit",
      workspaceId: "ws-inbox",
      sectionId: "sec-todo",
      title: "Verify 256 KiB whitelist projection on board.* MCP responses",
      description:
        "Ensure `SdkMcpBoard` enforces strict capability checks before & after `ProxyAppServiceAsync` and strips unexpected fields.",
      status: "todo",
      priority: "urgent",
      tags: ["mcp", "security"],
      checklist: [
        { id: "c1", text: "Block direct non-MCP proxy calls", done: true },
        { id: "c2", text: "Enforce <= 256 KiB payload ceiling", done: false },
        { id: "c3", text: "Run Native AOT publish check", done: false },
      ],
      images: [],
      startAtMs: baseNow - 7_200_000,
      dueAtMs: baseNow - 3_600_000, // Overdue!
      remindAtMs: baseNow - 5_400_000,
      reminderFiredAtMs: baseNow - 5_300_000,
      estimatedMinutes: 35,
      completedAtMs: null,
      sortOrder: 0,
      x: 56,
      y: 112,
      width: DEFAULT_TASK_WIDTH,
      height: 196,
      color: "danger",
      linkedPath: "/srv/workspace/MistyBerry/kernel/MistyBerry.Kernel/Packages/SdkMcpBoard.cs",
      linkedUrl: null,
      createdBy: "mcp:mistyberry-agent",
      updatedBy: "mcp:mistyberry-agent",
      revision: 2,
      createdAtMs: baseNow - 14_400_000,
      updatedAtMs: baseNow - 1_200_000,
    },
    {
      taskId: "task-sqlite-reminder",
      workspaceId: "ws-inbox",
      sectionId: "sec-todo",
      title: "Configure daemon PeriodicTimer for desktop reminder delivery",
      description:
        "Scan active due reminders every 15s and dispatch desktop notifications without ambient caller fallback.",
      status: "todo",
      priority: "medium",
      tags: ["sqlite", "daemon"],
      checklist: [
        { id: "c4", text: "Add reminder_fired_at_ms index", done: true },
        { id: "c5", text: "Reset fired flag when remindAtMs moves forward", done: false },
      ],
      images: [],
      startAtMs: baseNow + 3_600_000,
      dueAtMs: baseNow + 86_400_000,
      remindAtMs: baseNow + 7_200_000,
      reminderFiredAtMs: null,
      estimatedMinutes: 45,
      completedAtMs: null,
      sortOrder: 1,
      x: 56,
      y: 334,
      width: DEFAULT_TASK_WIDTH,
      height: 182,
      color: "neutral",
      linkedPath: null,
      linkedUrl: null,
      createdBy: "user",
      updatedBy: "user",
      revision: 1,
      createdAtMs: baseNow - 10_800_000,
      updatedAtMs: baseNow - 3_600_000,
    },
    {
      taskId: "task-fluent-canvas",
      workspaceId: "ws-inbox",
      sectionId: "sec-doing",
      title: "Build Fluent Mica whiteboard swimlanes & drag-to-status engine",
      description:
        "Hardware-composited Vue 3 canvas with cubic-bezier dependency arrows, cover image ObjectURL cache, and live status preview chip.",
      status: "in_progress",
      priority: "high",
      tags: ["whiteboard", "fluent-ui"],
      checklist: [
        { id: "c6", text: "Swimlane hit-test & auto-transition", done: true },
        { id: "c7", text: "Safe Blob ObjectURL image thumbnail", done: true },
        { id: "c8", text: "Cubic-bezier dependency SVG overlay", done: true },
        { id: "c9", text: "Dark Neutral Mica contrast audit", done: false },
      ],
      images: [
        {
          imageId: sampleImageId,
          taskId: "task-fluent-canvas",
          fileName: "whiteboard-swimlanes-blueprint.png",
          mimeType: "image/png",
          sizeBytes: samplePng.byteLength,
          width: 240,
          height: 112,
          caption: "Fluent swimlane layout & dependency flow",
          createdAtMs: baseNow - 5_000_000,
        },
      ],
      startAtMs: baseNow - 3_600_000,
      dueAtMs: baseNow + 14_400_000,
      remindAtMs: baseNow + 10_800_000,
      reminderFiredAtMs: null,
      estimatedMinutes: 60,
      completedAtMs: null,
      sortOrder: 0,
      x: 396,
      y: 112,
      width: DEFAULT_TASK_WIDTH,
      height: 268,
      color: "accent",
      linkedPath: "/srv/workspace/MistyBerry/apps/mistyberry-board/web",
      linkedUrl: "https://mistyberry.example/docs/ui-design-system",
      createdBy: "user",
      updatedBy: "user",
      revision: 3,
      createdAtMs: baseNow - 18_000_000,
      updatedAtMs: baseNow - 300_000,
    },
    {
      taskId: "task-forge-pack",
      workspaceId: "ws-inbox",
      sectionId: "sec-blocked",
      title: "Run airgapped Forge bwrap --unshare-net .mbpkg verification",
      description:
        "Waiting on whiteboard frontend & Native AOT server slices to stage unsigned candidate bundle.",
      status: "blocked",
      priority: "high",
      tags: ["forge", "mbpkg"],
      checklist: [
        { id: "c10", text: "Stage linux-x64 server + web dist", done: false },
        { id: "c11", text: "Verify zero signature.json in stage", done: false },
      ],
      images: [],
      startAtMs: null,
      dueAtMs: baseNow + 28_800_000,
      remindAtMs: null,
      reminderFiredAtMs: null,
      estimatedMinutes: 25,
      completedAtMs: null,
      sortOrder: 0,
      x: 736,
      y: 162,
      width: DEFAULT_TASK_WIDTH,
      height: 182,
      color: "warning",
      linkedPath: "/srv/workspace/MistyBerry/apps/mistyberry-board/build-mbpkg.sh",
      linkedUrl: null,
      createdBy: "user",
      updatedBy: "mcp:mistyberry-agent",
      revision: 2,
      createdAtMs: baseNow - 9_000_000,
      updatedAtMs: baseNow - 900_000,
    },
    {
      taskId: "task-schema-design",
      workspaceId: "ws-inbox",
      sectionId: "sec-done",
      title: "Design account-isolated SQLite WAL schema & magic-byte image store",
      description:
        "Completed `0001_initial.sql` covering workspaces, status swimlanes, tasks, images, notes, edges, and MCP idempotency receipts.",
      status: "done",
      priority: "medium",
      tags: ["sqlite", "schema"],
      checklist: [
        { id: "c12", text: "Strict account_id composite indexes", done: true },
        { id: "c13", text: "Reject SVG/HTML fake image uploads", done: true },
      ],
      images: [],
      startAtMs: baseNow - 28_800_000,
      dueAtMs: baseNow - 14_400_000,
      remindAtMs: null,
      reminderFiredAtMs: null,
      estimatedMinutes: 40,
      completedAtMs: baseNow - 16_200_000,
      sortOrder: 0,
      x: 1076,
      y: 112,
      width: DEFAULT_TASK_WIDTH,
      height: 182,
      color: "success",
      linkedPath: null,
      linkedUrl: null,
      createdBy: "user",
      updatedBy: "user",
      revision: 2,
      createdAtMs: baseNow - 32_000_000,
      updatedAtMs: baseNow - 16_200_000,
    },
  ]);

  const releaseSections = sectionsByWs.get("ws-release")!;
  tasksByWs.set("ws-release", [
    {
      taskId: "task-rel-1",
      workspaceId: "ws-release",
      sectionId: releaseSections[0]!.sectionId,
      title: "Audit locked NuGet & pnpm artifacts across 10 standalone packages",
      description: "Run check-packages.mjs and dotnet restore --locked-mode.",
      status: "todo",
      priority: "high",
      tags: ["release", "sdk"],
      checklist: [{ id: "r1", text: "Verify SDK tarball byte hash", done: true }],
      images: [],
      startAtMs: null,
      dueAtMs: baseNow + 43_200_000,
      remindAtMs: null,
      reminderFiredAtMs: null,
      estimatedMinutes: 30,
      completedAtMs: null,
      sortOrder: 0,
      x: 56,
      y: 112,
      width: DEFAULT_TASK_WIDTH,
      height: DEFAULT_TASK_HEIGHT,
      color: "neutral",
      linkedPath: null,
      linkedUrl: null,
      createdBy: "mcp:mistyberry-agent",
      updatedBy: "mcp:mistyberry-agent",
      revision: 1,
      createdAtMs: baseNow - 7_200_000,
      updatedAtMs: baseNow - 7_200_000,
    },
    {
      taskId: "task-rel-2",
      workspaceId: "ws-release",
      sectionId: releaseSections[1]!.sectionId,
      title: "Prepare ADR-0042 for MistyBerry Board static MCP tools",
      description: "Document zero-ambient-authority rules and no-hard-delete MCP boundary.",
      status: "in_progress",
      priority: "medium",
      tags: ["docs", "adr"],
      checklist: [],
      images: [],
      startAtMs: baseNow - 1_800_000,
      dueAtMs: baseNow + 21_600_000,
      remindAtMs: null,
      reminderFiredAtMs: null,
      estimatedMinutes: 20,
      completedAtMs: null,
      sortOrder: 0,
      x: 396,
      y: 112,
      width: DEFAULT_TASK_WIDTH,
      height: DEFAULT_TASK_HEIGHT,
      color: "accent",
      linkedPath: "/srv/workspace/MistyBerry/docs/adr",
      linkedUrl: null,
      createdBy: "user",
      updatedBy: "user",
      revision: 1,
      createdAtMs: baseNow - 3_600_000,
      updatedAtMs: baseNow - 1_800_000,
    },
  ]);

  const notesByWs = new Map<string, StickyNote[]>([
    [
      "ws-inbox",
      [
        {
          noteId: "note-mind-routing",
          workspaceId: "ws-inbox",
          text: "MistyBerry Mind Tip: Tasks mentioning MCP, kernel, or UI tokens automatically match this workspace via semantic tags.",
          color: "info",
          x: 396,
          y: 462,
          width: 280,
          height: 124,
          revision: 1,
          createdAtMs: baseNow - 12_000_000,
          updatedAtMs: baseNow - 12_000_000,
        },
        {
          noteId: "note-drag-hint",
          workspaceId: "ws-inbox",
          text: "Drag any card across swimlanes to auto-transition its status & stamp completion time.",
          color: "warning",
          x: 736,
          y: 392,
          width: 280,
          height: 124,
          revision: 1,
          createdAtMs: baseNow - 8_000_000,
          updatedAtMs: baseNow - 8_000_000,
        },
      ],
    ],
    ["ws-release", []],
  ]);

  const edgesByWs = new Map<string, BoardEdge[]>([
    [
      "ws-inbox",
      [
        {
          edgeId: "edge-1",
          workspaceId: "ws-inbox",
          fromTaskId: "task-fluent-canvas",
          toTaskId: "task-forge-pack",
          kind: "depends_on",
          label: "",
          createdAtMs: baseNow - 7_200_000,
          updatedAtMs: baseNow - 7_200_000,
        },
        {
          edgeId: "edge-2",
          workspaceId: "ws-inbox",
          fromTaskId: "task-mcp-audit",
          toTaskId: "task-forge-pack",
          kind: "depends_on",
          label: "",
          createdAtMs: baseNow - 7_000_000,
          updatedAtMs: baseNow - 7_000_000,
        },
        {
          edgeId: "edge-3",
          workspaceId: "ws-inbox",
          fromTaskId: "task-schema-design",
          toTaskId: "task-fluent-canvas",
          kind: "relates_to",
          label: "",
          createdAtMs: baseNow - 15_000_000,
          updatedAtMs: baseNow - 15_000_000,
        },
      ],
    ],
    ["ws-release", []],
  ]);

  function normalizeWorkspaceTasks(workspaceId: string): BoardTask[] {
    const sections = sectionsByWs.get(workspaceId) ?? [];
    const list = tasksByWs.get(workspaceId) ?? [];
    if (!sections.length) return list;
    const grouped = groupTasksBySection(list, sections);
    const orderedSections = [...sections].sort((a, b) => a.sortOrder - b.sortOrder);
    const normalized: BoardTask[] = [];
    for (const sec of orderedSections) {
      const bucket = grouped.get(sec.sectionId) ?? [];
      bucket.forEach((item, idx) => {
        const rect = computeFallbackTaskWorldRect(sec, idx);
        item.sectionId = sec.sectionId;
        item.sortOrder = idx;
        item.x = rect.x;
        item.y = rect.y;
        item.width = rect.width;
        normalized.push(item);
      });
    }
    tasksByWs.set(workspaceId, normalized);
    return normalized;
  }

  function recountActiveTasks(workspaceId: string) {
    const ws = workspaces.find((w) => w.workspaceId === workspaceId);
    if (!ws) return;
    const list = tasksByWs.get(workspaceId) ?? [];
    ws.activeTaskCount = list.filter(
      (t) => t.status !== "done" && t.status !== "cancelled",
    ).length;
  }

  function findTaskAcrossAll(taskId: string): { wsId: string; task: BoardTask } | null {
    for (const [wsId, list] of tasksByWs) {
      const found = list.find((t) => t.taskId === taskId);
      if (found) return { wsId, task: found };
    }
    return null;
  }

  function findSectionAcrossAll(
    sectionId: string,
  ): { wsId: string; section: BoardSection } | null {
    for (const [wsId, list] of sectionsByWs) {
      const found = list.find((s) => s.sectionId === sectionId);
      if (found) return { wsId, section: found };
    }
    return null;
  }

  function hasDependsOnCycle(
    edges: readonly BoardEdge[],
    fromTaskId: string,
    toTaskId: string,
  ): boolean {
    // Check if toTaskId can already reach fromTaskId via depends_on edges
    const visited = new Set<string>();
    const stack = [toTaskId];
    while (stack.length > 0) {
      const cur = stack.pop()!;
      if (cur === fromTaskId) return true;
      if (visited.has(cur)) continue;
      visited.add(cur);
      for (const e of edges) {
        if (e.kind === "depends_on" && e.fromTaskId === cur) {
          stack.push(e.toTaskId);
        }
      }
    }
    return false;
  }

  const sseSubscribers = new Set<(eventData: string) => void>();
  function broadcastUpdate(workspaceId: string, kind: string) {
    const payload = JSON.stringify({
      workspaceId,
      kind,
      timestampMs: Date.now(),
    });
    for (const notify of sseSubscribers) {
      notify(payload);
    }
  }

  const handlers: Partial<
    Record<DesktopMethod, (params: unknown) => unknown | Promise<unknown>>
  > = {
    "intents.send": (raw: unknown) => {
      const rec =
        raw && typeof raw === "object" ? (raw as Record<string, unknown>) : {};
      const payload =
        rec.payload && typeof rec.payload === "object"
          ? (rec.payload as Record<string, unknown>)
          : {};
      options?.onOpenWindowFromWidget?.({
        intent: typeof rec.intent === "string" ? rec.intent : "focus-task",
        ...payload,
      });
    },
    "widgets.openApp": (raw: unknown) => {
      const rec =
        raw && typeof raw === "object" ? (raw as Record<string, unknown>) : {};
      const params =
        rec.params && typeof rec.params === "object"
          ? (rec.params as Record<string, unknown>)
          : {};
      options?.onOpenWindowFromWidget?.(params);
    },
    "appBackend.request": (raw: unknown): DesktopAppBackendResponse => {
      const req = (raw ?? {}) as DesktopAppBackendWireRequest;
      const method = (req.method ?? "GET").toUpperCase();
      const rawPath = req.path ?? "/";
      const parsedUrl = new URL(rawPath, "http://mistyberry-board.local");
      const pathname = parsedUrl.pathname;
      const body =
        req.body && typeof req.body === "object" && !ArrayBuffer.isView(req.body)
          ? (req.body as Record<string, unknown>)
          : {};
      const now = Date.now();

      // GET /workspaces
      if (method === "GET" && pathname === "/workspaces") {
        for (const ws of workspaces) recountActiveTasks(ws.workspaceId);
        const defaultWs = workspaces.find((w) => w.isDefault) ?? workspaces[0];
        return jsonResponse(200, {
          defaultWorkspaceId: defaultWs?.workspaceId ?? "",
          items: workspaces,
        });
      }

      // POST /workspaces
      if (method === "POST" && pathname === "/workspaces") {
        const name = typeof body.name === "string" ? body.name.trim() : "";
        if (!name) {
          return jsonResponse(400, {
            code: "invalid_workspace_name",
            message: "Workspace name is required",
          });
        }
        const wsId = `ws-${createFallbackUuid().slice(0, 8)}`;
        const ws: BoardWorkspace = {
          workspaceId: wsId,
          name,
          description: typeof body.description === "string" ? body.description.trim() : "",
          status: "active",
          isDefault: false,
          tags: Array.isArray(body.tags)
            ? body.tags.filter((x): x is string => typeof x === "string")
            : [],
          linkedPath:
            typeof body.linkedPath === "string" && body.linkedPath.trim()
              ? body.linkedPath.trim()
              : null,
          linkedUrl:
            typeof body.linkedUrl === "string" && body.linkedUrl.trim()
              ? body.linkedUrl.trim()
              : null,
          activeTaskCount: 0,
          revision: 1,
          createdBy: "user",
          updatedBy: "user",
          createdAtMs: now,
          updatedAtMs: now,
        };
        workspaces.push(ws);
        const sections =
          body.createDefaultSwimlanes === false
            ? [createDefaultSections(wsId, now)[0]!]
            : createDefaultSections(wsId, now);
        sectionsByWs.set(wsId, sections);
        tasksByWs.set(wsId, []);
        notesByWs.set(wsId, []);
        edgesByWs.set(wsId, []);
        broadcastUpdate(wsId, "workspace-created");
        return jsonResponse(201, {
          workspace: ws,
          sections,
          tasks: [],
          notes: [],
          edges: [],
          serverTimeMs: now,
        });
      }

      // GET / PUT / DELETE /workspaces/{workspaceId}
      const wsMatch = /^\/workspaces\/([^/]+)$/.exec(pathname);
      if (wsMatch?.[1]) {
        const wsId = decodeURIComponent(wsMatch[1]);
        const ws = workspaces.find((w) => w.workspaceId === wsId);
        if (!ws) {
          return jsonResponse(404, { code: "not_found", message: "Workspace not found" });
        }
        if (method === "GET") {
          normalizeWorkspaceTasks(wsId);
          recountActiveTasks(wsId);
          return jsonResponse(200, {
            workspace: ws,
            sections: sectionsByWs.get(wsId) ?? [],
            tasks: tasksByWs.get(wsId) ?? [],
            notes: notesByWs.get(wsId) ?? [],
            edges: edgesByWs.get(wsId) ?? [],
            serverTimeMs: now,
          });
        }
        if (method === "PUT") {
          if (
            typeof body.expectedRevision === "number" &&
            body.expectedRevision !== ws.revision
          ) {
            return jsonResponse(409, {
              code: "revision_conflict",
              message: "Workspace revision conflict",
            });
          }
          if (typeof body.name === "string" && body.name.trim()) ws.name = body.name.trim();
          if (typeof body.description === "string") ws.description = body.description.trim();
          if (body.status === "active" || body.status === "archived") ws.status = body.status;
          if (Array.isArray(body.tags)) {
            ws.tags = body.tags.filter((x): x is string => typeof x === "string");
          }
          if ("linkedPath" in body) {
            ws.linkedPath =
              typeof body.linkedPath === "string" && body.linkedPath.trim()
                ? body.linkedPath.trim()
                : null;
          }
          if ("linkedUrl" in body) {
            ws.linkedUrl =
              typeof body.linkedUrl === "string" && body.linkedUrl.trim()
                ? body.linkedUrl.trim()
                : null;
          }
          ws.revision += 1;
          ws.updatedAtMs = now;
          broadcastUpdate(wsId, "workspace-updated");
          return jsonResponse(200, { workspace: ws });
        }
        if (method === "DELETE") {
          if (ws.isDefault || workspaces.length <= 1) {
            return jsonResponse(400, {
              code: "cannot_delete_default_workspace",
              message: "Cannot delete default workspace",
            });
          }
          const idx = workspaces.findIndex((w) => w.workspaceId === wsId);
          if (idx >= 0) workspaces.splice(idx, 1);
          sectionsByWs.delete(wsId);
          tasksByWs.delete(wsId);
          notesByWs.delete(wsId);
          edgesByWs.delete(wsId);
          return jsonResponse(200, { deleted: true });
        }
      }

      // POST /workspaces/{workspaceId}/sections
      const createSecMatch = /^\/workspaces\/([^/]+)\/sections$/.exec(pathname);
      if (method === "POST" && createSecMatch?.[1]) {
        const wsId = decodeURIComponent(createSecMatch[1]);
        const list = sectionsByWs.get(wsId);
        if (!list) {
          return jsonResponse(404, { code: "not_found", message: "Workspace not found" });
        }
        const maxRight = list.reduce((m, s) => Math.max(m, s.x + s.width), 8);
        const section: BoardSection = {
          sectionId: `sec-${createFallbackUuid().slice(0, 8)}`,
          workspaceId: wsId,
          name: typeof body.name === "string" && body.name.trim() ? body.name.trim() : "Section",
          boundStatus:
            typeof body.boundStatus === "string" ? (body.boundStatus as TaskStatus) : null,
          color: typeof body.color === "string" ? (body.color as SectionColor) : "neutral",
          x: typeof body.x === "number" ? body.x : maxRight + 32,
          y: typeof body.y === "number" ? body.y : 52,
          width: typeof body.width === "number" ? clampSectionWidth(body.width) : 312,
          height: typeof body.height === "number" ? clampSectionHeight(body.height) : 580,
          sortOrder: list.length,
          updatedAtMs: now,
        };
        list.push(section);
        broadcastUpdate(wsId, "section-created");
        return jsonResponse(201, { section });
      }

      // PUT / DELETE /sections/{sectionId}
      const secMatch = /^\/sections\/([^/]+)$/.exec(pathname);
      if (secMatch?.[1]) {
        const sectionId = decodeURIComponent(secMatch[1]);
        const found = findSectionAcrossAll(sectionId);
        if (!found) {
          return jsonResponse(404, { code: "not_found", message: "Section not found" });
        }
        const { wsId, section } = found;
        if (method === "PUT") {
          if (typeof body.name === "string" && body.name.trim()) section.name = body.name.trim();
          if (body.updateBoundStatus || "boundStatus" in body) {
            section.boundStatus =
              typeof body.boundStatus === "string" ? (body.boundStatus as TaskStatus) : null;
          }
          if (typeof body.color === "string") section.color = body.color as SectionColor;
          if (typeof body.x === "number") section.x = body.x;
          if (typeof body.y === "number") section.y = body.y;
          if (typeof body.width === "number") section.width = clampSectionWidth(body.width);
          if (typeof body.height === "number") section.height = clampSectionHeight(body.height);
          if (typeof body.sortOrder === "number") section.sortOrder = body.sortOrder;
          section.updatedAtMs = now;
          normalizeWorkspaceTasks(wsId);
          broadcastUpdate(wsId, "section-updated");
          return jsonResponse(200, { section });
        }
        if (method === "DELETE") {
          const list = sectionsByWs.get(wsId) ?? [];
          if (list.length <= 1) {
            return jsonResponse(400, {
              code: "cannot_delete_last_section",
              message: "Cannot delete the last swimlane in workspace",
            });
          }
          const idx = list.findIndex((s) => s.sectionId === sectionId);
          if (idx >= 0) list.splice(idx, 1);
          for (const task of tasksByWs.get(wsId) ?? []) {
            if (task.sectionId === sectionId) {
              const dest = resolveTaskSection({ sectionId: null, status: task.status }, list)!;
              task.sectionId = dest.sectionId;
              task.sortOrder = Number.MAX_SAFE_INTEGER;
              if (dest.boundStatus !== null && dest.boundStatus !== task.status) {
                const prev = task.status;
                task.status = dest.boundStatus;
                if (task.status === "done" && prev !== "done") task.completedAtMs = now;
                else if (task.status !== "done" && prev === "done") task.completedAtMs = null;
              }
            }
          }
          normalizeWorkspaceTasks(wsId);
          recountActiveTasks(wsId);
          broadcastUpdate(wsId, "section-deleted");
          return jsonResponse(200, { deleted: true });
        }
      }

      // POST /workspaces/{workspaceId}/tasks
      const createTaskMatch = /^\/workspaces\/([^/]+)\/tasks$/.exec(pathname);
      if (method === "POST" && createTaskMatch?.[1]) {
        const wsId = decodeURIComponent(createTaskMatch[1]);
        const list = tasksByWs.get(wsId);
        const sections = sectionsByWs.get(wsId);
        if (!list || !sections) {
          return jsonResponse(404, { code: "not_found", message: "Workspace not found" });
        }
        let updatedSection: BoardSection | null = null;
        if (sections.length === 0) {
          const fallbackSec = createDefaultSections(wsId, now)[0]!;
          sections.push(fallbackSec);
          updatedSection = fallbackSec;
        }
        let status: TaskStatus =
          typeof body.status === "string" ? (body.status as TaskStatus) : "todo";
        const requestedSecId =
          typeof body.sectionId === "string" && body.sectionId.trim()
            ? body.sectionId.trim()
            : null;
        const targetSection =
          (requestedSecId ? sections.find((s) => s.sectionId === requestedSecId) : null) ??
          resolveTaskSection({ sectionId: null, status }, sections)!;
        const sectionId = targetSection.sectionId;
        if (targetSection.boundStatus) {
          status = targetSection.boundStatus;
        }

        const existingInTarget = list.filter((t) => t.sectionId === sectionId).length;
        const requestedIndex =
          typeof body.targetIndex === "number"
            ? body.targetIndex
            : typeof body.sortOrder === "number"
              ? body.sortOrder
              : existingInTarget;
        const initialRect = computeFallbackTaskWorldRect(targetSection, existingInTarget);

        const task: BoardTask = {
          taskId: `task-${createFallbackUuid().slice(0, 8)}`,
          workspaceId: wsId,
          sectionId,
          title: typeof body.title === "string" && body.title.trim() ? body.title.trim() : "Task",
          description: typeof body.description === "string" ? body.description : "",
          status,
          priority:
            typeof body.priority === "string" ? (body.priority as TaskPriority) : "medium",
          tags: Array.isArray(body.tags)
            ? body.tags.filter((x): x is string => typeof x === "string")
            : [],
          checklist: Array.isArray(body.checklist) ? (body.checklist as ChecklistItem[]) : [],
          images: [],
          startAtMs: typeof body.startAtMs === "number" ? body.startAtMs : null,
          dueAtMs: typeof body.dueAtMs === "number" ? body.dueAtMs : null,
          remindAtMs: typeof body.remindAtMs === "number" ? body.remindAtMs : null,
          reminderFiredAtMs: null,
          estimatedMinutes:
            typeof body.estimatedMinutes === "number" ? body.estimatedMinutes : null,
          completedAtMs: status === "done" ? now : null,
          sortOrder: existingInTarget,
          x: initialRect.x,
          y: initialRect.y,
          width: initialRect.width,
          height: DEFAULT_TASK_HEIGHT,
          color: typeof body.color === "string" ? (body.color as SectionColor) : "neutral",
          linkedPath:
            typeof body.linkedPath === "string" && body.linkedPath.trim()
              ? body.linkedPath.trim()
              : null,
          linkedUrl:
            typeof body.linkedUrl === "string" && body.linkedUrl.trim()
              ? body.linkedUrl.trim()
              : null,
          createdBy: "user",
          updatedBy: "user",
          revision: 1,
          createdAtMs: now,
          updatedAtMs: now,
        };
        list.push(task);
        const reordered = applyTaskReorder(list, task.taskId, targetSection, requestedIndex, sections, {
          nextStatus: status,
          nowMs: now,
        });
        tasksByWs.set(wsId, reordered);
        const savedTask = reordered.find((t) => t.taskId === task.taskId) ?? task;
        recountActiveTasks(wsId);
        broadcastUpdate(wsId, "task-created");
        return jsonResponse(201, { task: savedTask, updatedSection, reorderedTasks: reordered });
      }

      // PUT / DELETE /tasks/{taskId}
      const taskMatch = /^\/tasks\/([^/]+)$/.exec(pathname);
      if (taskMatch?.[1]) {
        const taskId = decodeURIComponent(taskMatch[1]);
        const found = findTaskAcrossAll(taskId);
        if (!found) {
          return jsonResponse(404, { code: "not_found", message: "Task not found" });
        }
        const { wsId, task } = found;
        const sections = sectionsByWs.get(wsId) ?? [];
        const list = tasksByWs.get(wsId) ?? [];

        if (method === "PUT") {
          if (
            typeof body.expectedRevision === "number" &&
            body.expectedRevision !== task.revision
          ) {
            return jsonResponse(409, {
              code: "revision_conflict",
              message: "Task revision conflict",
            });
          }
          if (typeof body.title === "string" && body.title.trim()) task.title = body.title.trim();
          if (typeof body.description === "string") task.description = body.description;
          if (typeof body.priority === "string") task.priority = body.priority as TaskPriority;
          if (Array.isArray(body.tags)) {
            task.tags = body.tags.filter((x): x is string => typeof x === "string");
          }
          if (Array.isArray(body.checklist)) {
            task.checklist = body.checklist as ChecklistItem[];
          }
          if (body.updateStartAt || "startAtMs" in body) {
            task.startAtMs = typeof body.startAtMs === "number" ? body.startAtMs : null;
          }
          if (body.updateDueAt || "dueAtMs" in body) {
            task.dueAtMs = typeof body.dueAtMs === "number" ? body.dueAtMs : null;
          }
          if (body.updateRemindAt || "remindAtMs" in body) {
            const nextRemind = typeof body.remindAtMs === "number" ? body.remindAtMs : null;
            if (nextRemind !== null && nextRemind > now) {
              task.reminderFiredAtMs = null;
            }
            task.remindAtMs = nextRemind;
          }
          if (body.updateEstimatedMinutes || "estimatedMinutes" in body) {
            task.estimatedMinutes =
              typeof body.estimatedMinutes === "number" ? body.estimatedMinutes : null;
          }
          if (body.updateLinkedContext || "linkedPath" in body || "linkedUrl" in body) {
            if ("linkedPath" in body) {
              task.linkedPath =
                typeof body.linkedPath === "string" && body.linkedPath.trim()
                  ? body.linkedPath.trim()
                  : null;
            }
            if ("linkedUrl" in body) {
              task.linkedUrl =
                typeof body.linkedUrl === "string" && body.linkedUrl.trim()
                  ? body.linkedUrl.trim()
                  : null;
            }
          }
          if (typeof body.color === "string") task.color = body.color as SectionColor;

          const prevStatus = task.status;
          const updatedSection: BoardSection | null = null;
          const currentSection = resolveTaskSection(task, sections)!;
          const explicitSectionUpdate = Boolean(body.updateSectionId || "sectionId" in body);
          const requestedSecId =
            typeof body.sectionId === "string" && body.sectionId.trim()
              ? body.sectionId.trim()
              : null;
          const requestedTargetIndex =
            typeof body.targetIndex === "number"
              ? body.targetIndex
              : typeof body.sortOrder === "number"
                ? body.sortOrder
                : undefined;

          let destSection = currentSection;
          let nextStatus = task.status;

          if (explicitSectionUpdate) {
            destSection =
              (requestedSecId ? sections.find((s) => s.sectionId === requestedSecId) : null) ??
              (typeof body.status === "string"
                ? sections.find((s) => s.boundStatus === body.status)
                : null) ??
              currentSection;

            if (destSection.sectionId !== currentSection.sectionId) {
              nextStatus =
                destSection.boundStatus ??
                (typeof body.status === "string" ? (body.status as TaskStatus) : task.status);
            } else if (typeof body.status === "string" && body.status !== task.status) {
              nextStatus = body.status as TaskStatus;
              if (destSection.boundStatus !== null && destSection.boundStatus !== nextStatus) {
                const matching = sections.find((s) => s.boundStatus === nextStatus);
                if (matching) destSection = matching;
              }
            } else if (destSection.boundStatus !== null && task.sectionId === null) {
              nextStatus = destSection.boundStatus;
            }
          } else if (typeof body.status === "string") {
            nextStatus = body.status as TaskStatus;
            if (currentSection.boundStatus !== nextStatus) {
              const matching = sections.find((s) => s.boundStatus === nextStatus);
              if (matching) destSection = matching;
            }
          }

          task.status = nextStatus;
          if (task.status === "done" && prevStatus !== "done") {
            task.completedAtMs = now;
          } else if (task.status !== "done" && prevStatus === "done") {
            task.completedAtMs = null;
          }

          task.revision += 1;
          task.updatedAtMs = now;

          const groupedBefore = groupTasksBySection(list, sections);
          const currentLane = groupedBefore.get(currentSection.sectionId) ?? [];
          const currentIdx = Math.max(
            0,
            currentLane.findIndex((item) => item.taskId === task.taskId),
          );
          const effectiveTargetIndex =
            requestedTargetIndex !== undefined
              ? requestedTargetIndex
              : destSection.sectionId !== currentSection.sectionId
                ? Number.MAX_SAFE_INTEGER
                : currentIdx;

          const reordered = applyTaskReorder(
            list,
            task.taskId,
            destSection,
            effectiveTargetIndex,
            sections,
            { nextStatus: task.status, nowMs: now },
          );
          tasksByWs.set(wsId, reordered);
          const savedTask = reordered.find((item) => item.taskId === task.taskId) ?? task;
          recountActiveTasks(wsId);
          broadcastUpdate(wsId, "task-updated");
          return jsonResponse(200, {
            task: savedTask,
            updatedSection,
            reorderedTasks: reordered,
          });
        }

        if (method === "DELETE") {
          const idx = list.findIndex((t) => t.taskId === taskId);
          if (idx >= 0) list.splice(idx, 1);
          normalizeWorkspaceTasks(wsId);
          const edges = edgesByWs.get(wsId) ?? [];
          edgesByWs.set(
            wsId,
            edges.filter((e) => e.fromTaskId !== taskId && e.toTaskId !== taskId),
          );
          recountActiveTasks(wsId);
          broadcastUpdate(wsId, "task-deleted");
          return jsonResponse(200, { deleted: true });
        }
      }

      // POST /tasks/{taskId}/images
      const uploadImgMatch = /^\/tasks\/([^/]+)\/images$/.exec(pathname);
      if (method === "POST" && uploadImgMatch?.[1]) {
        const taskId = decodeURIComponent(uploadImgMatch[1]);
        const found = findTaskAcrossAll(taskId);
        if (!found) {
          return jsonResponse(404, { code: "not_found", message: "Task not found" });
        }
        const rawBytes =
          req.body instanceof Uint8Array
            ? req.body
            : req.body instanceof ArrayBuffer
              ? new Uint8Array(req.body)
              : ArrayBuffer.isView(req.body)
                ? new Uint8Array(req.body.buffer, req.body.byteOffset, req.body.byteLength)
                : new Uint8Array(0);
        const check = validateImageBytes(rawBytes);
        if (!check.ok) {
          return jsonResponse(400, {
            code: "invalid_image_format",
            message: `Invalid image upload (${check.reason})`,
          });
        }
        if (found.task.images.length >= 12) {
          return jsonResponse(400, {
            code: "too_many_images",
            message: "Maximum 12 images per task",
          });
        }
        const imageId = createFallbackUuid().replace(/-/g, "").toLowerCase();
        const copy = new Uint8Array(rawBytes.byteLength);
        copy.set(rawBytes);
        imageBytesById.set(imageId, { mimeType: check.detectedMime, bytes: copy });

        const image: TaskImage = {
          imageId,
          taskId,
          fileName: parsedUrl.searchParams.get("fileName") || "attachment.png",
          mimeType: check.detectedMime,
          sizeBytes: copy.byteLength,
          width: null,
          height: null,
          caption: parsedUrl.searchParams.get("caption") || "",
          createdAtMs: now,
        };
        found.task.images.push(image);
        found.task.revision += 1;
        found.task.updatedAtMs = now;
        broadcastUpdate(found.wsId, "image-uploaded");
        const payloadText = JSON.stringify({ image, taskRevision: found.task.revision });
        return {
          status: 201,
          headers: { "content-type": "application/json" },
          bodyText: payloadText,
          bodyBytes: new TextEncoder().encode(payloadText),
        };
      }

      // GET /images/{imageId}
      const getImgMatch = /^\/images\/([^/]+)$/.exec(pathname);
      if (method === "GET" && getImgMatch?.[1]) {
        const imageId = decodeURIComponent(getImgMatch[1]);
        const stored = imageBytesById.get(imageId);
        if (!stored) {
          return jsonResponse(404, { code: "not_found", message: "Image not found" });
        }
        return {
          status: 200,
          headers: {
            "content-type": stored.mimeType,
            "x-content-type-options": "nosniff",
          },
          bodyText: "",
          bodyBytes: stored.bytes,
        };
      }

      // DELETE /tasks/{taskId}/images/{imageId}
      const delImgMatch = /^\/tasks\/([^/]+)\/images\/([^/]+)$/.exec(pathname);
      if (method === "DELETE" && delImgMatch?.[1] && delImgMatch?.[2]) {
        const taskId = decodeURIComponent(delImgMatch[1]);
        const imageId = decodeURIComponent(delImgMatch[2]);
        const found = findTaskAcrossAll(taskId);
        if (!found) {
          return jsonResponse(404, { code: "not_found", message: "Task not found" });
        }
        found.task.images = found.task.images.filter((img) => img.imageId !== imageId);
        imageBytesById.delete(imageId);
        found.task.revision += 1;
        found.task.updatedAtMs = now;
        broadcastUpdate(found.wsId, "image-deleted");
        return jsonResponse(200, { deleted: true, taskRevision: found.task.revision });
      }

      // POST /workspaces/{workspaceId}/notes
      const createNoteMatch = /^\/workspaces\/([^/]+)\/notes$/.exec(pathname);
      if (method === "POST" && createNoteMatch?.[1]) {
        const wsId = decodeURIComponent(createNoteMatch[1]);
        const list = notesByWs.get(wsId);
        if (!list) {
          return jsonResponse(404, { code: "not_found", message: "Workspace not found" });
        }
        const note: StickyNote = {
          noteId: `note-${createFallbackUuid().slice(0, 8)}`,
          workspaceId: wsId,
          text: typeof body.text === "string" ? body.text : "",
          color: typeof body.color === "string" ? (body.color as SectionColor) : "warning",
          x: typeof body.x === "number" ? body.x : 120 + list.length * 36,
          y: typeof body.y === "number" ? body.y : 660,
          width: typeof body.width === "number" ? body.width : 248,
          height: typeof body.height === "number" ? body.height : 140,
          revision: 1,
          createdAtMs: now,
          updatedAtMs: now,
        };
        list.push(note);
        broadcastUpdate(wsId, "note-created");
        return jsonResponse(201, { note });
      }

      // PUT / DELETE /notes/{noteId}
      const noteMatch = /^\/notes\/([^/]+)$/.exec(pathname);
      if (noteMatch?.[1]) {
        const noteId = decodeURIComponent(noteMatch[1]);
        for (const [wsId, list] of notesByWs) {
          const idx = list.findIndex((n) => n.noteId === noteId);
          if (idx >= 0) {
            const note = list[idx]!;
            if (method === "PUT") {
              if (typeof body.text === "string") note.text = body.text;
              if (typeof body.color === "string") note.color = body.color as SectionColor;
              if (typeof body.x === "number") note.x = body.x;
              if (typeof body.y === "number") note.y = body.y;
              if (typeof body.width === "number") note.width = body.width;
              if (typeof body.height === "number") note.height = body.height;
              note.revision += 1;
              note.updatedAtMs = now;
              broadcastUpdate(wsId, "note-updated");
              return jsonResponse(200, { note });
            }
            if (method === "DELETE") {
              list.splice(idx, 1);
              broadcastUpdate(wsId, "note-deleted");
              return jsonResponse(200, { deleted: true });
            }
          }
        }
        return jsonResponse(404, { code: "not_found", message: "Note not found" });
      }

      // POST /workspaces/{workspaceId}/edges
      const createEdgeMatch = /^\/workspaces\/([^/]+)\/edges$/.exec(pathname);
      if (method === "POST" && createEdgeMatch?.[1]) {
        const wsId = decodeURIComponent(createEdgeMatch[1]);
        const list = edgesByWs.get(wsId);
        if (!list) {
          return jsonResponse(404, { code: "not_found", message: "Workspace not found" });
        }
        const fromTaskId = typeof body.fromTaskId === "string" ? body.fromTaskId : "";
        const toTaskId = typeof body.toTaskId === "string" ? body.toTaskId : "";
        const kind: EdgeKind = body.kind === "relates_to" ? "relates_to" : "depends_on";
        if (!fromTaskId || !toTaskId || fromTaskId === toTaskId) {
          return jsonResponse(400, {
            code: "invalid_edge",
            message: "Self-loop edge is not allowed",
          });
        }
        if (kind === "depends_on" && hasDependsOnCycle(list, fromTaskId, toTaskId)) {
          return jsonResponse(400, {
            code: "edge_cycle_detected",
            message: "Dependency cycle detected",
          });
        }
        const existing = list.find(
          (e) => e.fromTaskId === fromTaskId && e.toTaskId === toTaskId && e.kind === kind,
        );
        if (existing) {
          return jsonResponse(200, { edge: existing });
        }
        const edge: BoardEdge = {
          edgeId: `edge-${createFallbackUuid().slice(0, 8)}`,
          workspaceId: wsId,
          fromTaskId,
          toTaskId,
          kind,
          label: typeof body.label === "string" ? body.label : "",
          createdAtMs: now,
          updatedAtMs: now,
        };
        list.push(edge);
        broadcastUpdate(wsId, "edge-created");
        return jsonResponse(201, { edge });
      }

      // DELETE /edges/{edgeId}
      const edgeMatch = /^\/edges\/([^/]+)$/.exec(pathname);
      if (method === "DELETE" && edgeMatch?.[1]) {
        const edgeId = decodeURIComponent(edgeMatch[1]);
        for (const [wsId, list] of edgesByWs) {
          const idx = list.findIndex((e) => e.edgeId === edgeId);
          if (idx >= 0) {
            list.splice(idx, 1);
            broadcastUpdate(wsId, "edge-deleted");
            return jsonResponse(200, { deleted: true });
          }
        }
        return jsonResponse(404, { code: "not_found", message: "Edge not found" });
      }

      // GET /widget/summary
      if (method === "GET" && pathname === "/widget/summary") {
        const activeWsIds = new Set(
          workspaces.filter((w) => w.status === "active").map((w) => w.workspaceId),
        );
        const allTasks: BoardTask[] = [];
        for (const [wsId, list] of tasksByWs) {
          if (activeWsIds.has(wsId)) allTasks.push(...list);
        }
        const todoCount = allTasks.filter((t) => t.status === "todo").length;
        const inProgressCount = allTasks.filter((t) => t.status === "in_progress").length;
        const blockedCount = allTasks.filter((t) => t.status === "blocked").length;
        const doneCount = allTasks.filter((t) => t.status === "done").length;
        const overdueCount = allTasks.filter((t) => isTaskOverdue(t, now)).length;
        const focusTasks = allTasks
          .filter((t) => t.status !== "done" && t.status !== "cancelled")
          .sort((a, b) => {
            const aOver = isTaskOverdue(a, now) ? 0 : 1;
            const bOver = isTaskOverdue(b, now) ? 0 : 1;
            if (aOver !== bOver) return aOver - bOver;
            const aDoing = a.status === "in_progress" ? 0 : 1;
            const bDoing = b.status === "in_progress" ? 0 : 1;
            if (aDoing !== bDoing) return aDoing - bDoing;
            return (a.dueAtMs ?? Infinity) - (b.dueAtMs ?? Infinity);
          })
          .slice(0, 5);

        return jsonResponse(200, {
          activeWorkspaceCount: activeWsIds.size,
          todoCount,
          inProgressCount,
          blockedCount,
          doneCount,
          overdueCount,
          focusTasks,
        });
      }

      return jsonResponse(404, {
        code: "not_found",
        message: `Unhandled preview route ${method} ${pathname}`,
      });
    },
  };

  function installSseFetchShim(): () => void {
    if (typeof globalThis.fetch !== "function") return () => undefined;
    const originalFetch = globalThis.fetch.bind(globalThis);
    globalThis.fetch = async (input: RequestInfo | URL, init?: RequestInit) => {
      const urlStr =
        typeof input === "string"
          ? input
          : input instanceof URL
            ? input.href
            : input.url;
      if (urlStr.includes("/api/apps/mistyberry-board/events/stream")) {
        const encoder = new TextEncoder();
        let listener: ((data: string) => void) | undefined;
        const stream = new ReadableStream<Uint8Array>({
          start(controller) {
            controller.enqueue(encoder.encode(": connected\n\n"));
            listener = (data: string) => {
              try {
                controller.enqueue(
                  encoder.encode(`event: board-updated\ndata: ${data}\n\n`),
                );
              } catch {
                // Stream closed
              }
            };
            sseSubscribers.add(listener);
            init?.signal?.addEventListener(
              "abort",
              () => {
                if (listener) sseSubscribers.delete(listener);
                try {
                  controller.close();
                } catch {
                  // Already closed
                }
              },
              { once: true },
            );
          },
          cancel() {
            if (listener) sseSubscribers.delete(listener);
          },
        });
        return new Response(stream, {
          status: 200,
          headers: { "Content-Type": "text/event-stream" },
        });
      }
      return originalFetch(input, init);
    };
    return () => {
      globalThis.fetch = originalFetch;
    };
  }

  return {
    handlers,
    installSseFetchShim,
  };
}
