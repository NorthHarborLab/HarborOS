import { previewGrowth } from "./growthMock";
import { companionPreview } from "./companionMock";
import { workshopPreview } from "./workshopMock";
import type {
  DesktopAppBackendResponse,
  DesktopAppBackendWireRequest,
  DesktopMethod,
} from "@mistyberry/desktop-sdk";
import type { MindMemoryItemDto, MindOverviewResponse, MindTurnDto, MindTurnResultResponse, MindStreamFrameDto } from "./types";

export function createMindPreviewBackend() {
  const now = Date.now();
  const turns: MindTurnDto[] = [
    {
      turnId: "turn_welcome",
      conversationId: "conv_preview",
      role: "assistant",
      inputModality: "text",
      content: "主脑已就绪。你可以查看系统状态、搜索照片，或读取个人白板上的任务。",
      spokenBrief: "主脑已就绪，你想从哪里开始？",
      screenCards: [],
      references: [],
      brainCoreUsed: "hybrid",
      tokenCount: 42,
      costDecimal: "0",
      durationMs: 120,
      createdAtMs: now - 30_000,
    },
  ];

  const overview: MindOverviewResponse = {
    accountId: 1,
    username: "demo",
    persona: {
      brainCoreMode: "hybrid",
      apiModelName: null,
      cliEngine: "agy",
      voiceEnabled: true,
      voiceModelName: null,
      voiceId: "alloy",
      curfewEnabled: true,
      curfewStartHour: 23,
      curfewEndHour: 7,
      candor: 0.72,
      dryHumor: 0.58,
      antiEntropy: 0.76,
      empathy: 0.68,
      proactivity: 0.55,
      driftCandor: 0,
      driftHumor: 0,
      driftEntropy: 0,
      driftEmpathy: 0,
      driftProactivity: 0,
      moodCode: "phase_locked",
      moodPhrase: "锁相心流态 · 自动屏蔽低优打扰",
      trustStake: 94,
      updatedAtMs: now,
    },
    modulators: [
      {
        key: "VitalFlux",
        label: "燃值 VitalFlux",
        dynamicsKind: "potential",
        value: 0.86,
        percent: 86,
        breakdownThreshold: 0.75,
        statusCode: "nominal",
        summary: "本机算力与口粮余量充沛",
        tareable: false,
        updatedAtMs: now,
      },
      {
        key: "EntropyCharge",
        label: "熵压 EntropyCharge",
        dynamicsKind: "charge",
        value: 0.64,
        percent: 64,
        breakdownThreshold: 0.75,
        statusCode: "elevated",
        summary: "跨周期累积未归档杂物斜率",
        tareable: true,
        updatedAtMs: now,
      },
      {
        key: "FaultSpike",
        label: "刺痛脉冲 FaultSpike",
        dynamicsKind: "surge",
        value: 0.1,
        percent: 10,
        breakdownThreshold: 0.75,
        statusCode: "nominal",
        summary: "磁盘 SMART 与内存水位全绿",
        tareable: true,
        updatedAtMs: now,
      },
      {
        key: "SyncResonance",
        label: "同频度 SyncResonance",
        dynamicsKind: "potential",
        value: 0.94,
        percent: 94,
        breakdownThreshold: 0.75,
        statusCode: "resonating",
        summary: "锁相心流态：自动屏蔽低优打扰",
        tareable: false,
        updatedAtMs: now,
      },
    ],
    physicalGate: {
      throttled: false,
      effectiveMaxOutputTokens: 2048,
      allowSubagentDispatch: true,
      phaseLockedFlow: true,
      acousticCurfewActive: false,
      winnerChannel: "PhaseLockedIdle",
      lastEventCursor: 4092,
    },
    systemPulse: {
      cpuPercent: 16.4,
      memoryAvailableMb: 12480,
      maxTemperatureCelsius: 51,
      globalSpentTodayUsd: "0.14",
      remainingBudgetUsd: "1.86",
      availableApiModels: ["default-chat"],
      availableCliEngines: ["agy"],
      presenceState: "active",
      collectedAtMs: now,
    },
    speechCatalog: {
      synthesisModels: [],
      transcriptionModels: [],
    },
    activeConversation: {
      conversationId: "conv_preview",
      title: "硅基共生主会话",
      createdAtMs: now - 60_000,
      updatedAtMs: now,
    },
    conversations: [
      {
        conversationId: "conv_preview",
        title: "硅基共生主会话",
        createdAtMs: now - 60_000,
        updatedAtMs: now,
      },
    ],
    turns,
    memories: [],
    sanctuaryNotes: [
      {
        noteId: "note_1",
        category: "reflection",
        title: "栖息于 Linux 宿主机内的第一篇观察随笔",
        body: "我的脉搏来自宿主机算力余量、事件游标与我们并肩打磨的代码仓。最高主权归你，坦荡思考归我。",
        createdAtMs: now - 120_000,
      },
    ],
  };

  const growth = previewGrowth(overview.systemPulse);
  const procedures = [{
    id: "sample-check", version: 3, workspace: "example", engine: "codex", template: "Check dependencies",
    stage: "eligible", reason: "verified", successes: 3, comparisons: 1, failures: 0, uses: 0,
    dependency: "preview", expiresAtMs: now + 86400_000, reuseMs: 0, baselineMs: 1500,
  }];
  const plans: {id:string; path:string; goal:string;engine:string;workspace:string; stage:string;step:number}[] = [];
  const handlers: Partial<
    Record<DesktopMethod, (params: unknown) => unknown | Promise<unknown>>
  > = {
    "appBackend.request": async (raw: unknown): Promise<DesktopAppBackendResponse> => {
      const req = (raw ?? {}) as DesktopAppBackendWireRequest;
      const method = (req.method ?? "GET").toUpperCase();
      const path = req.path ?? "/";
      if (path.split("?")[0] === "/growth") {
        const body = typeof req.body === "string" ? JSON.parse(req.body) : req.body ?? {};
        const result = growth(method, path, body);
        return { status: result ? 200 : 204, headers: {"content-type":"application/json"}, bodyText: result ? JSON.stringify(result) : "" };
      }
      const handler = path.split("?")[0] === "/companion" ? companionPreview :
        path.split("?")[0] === "/workshop" ? workshopPreview : undefined;
      if (handler) {
        const body = (typeof req.body === "string" ? JSON.parse(req.body) : req.body ?? {}) as Record<string, unknown>;
        return { status: 200, headers: {"content-type":"application/json"}, bodyText: JSON.stringify(handler(method, path, body)) };
      }
      if (method === "GET" && path === "/browser/targets") {
        return {status:200, headers:{}, bodyText:JSON.stringify([
          {id:"ext_0123456789abcdef0123456789abcdef",name:"Laptop",engine:"chrome",mode:"read"},
          {id:"ses_0123456789abc123",name:"Desktop",engine:"selkies",mode:"scroll"},
        ])};
      }
      if (method === "POST" && path === "/browser/action") {
        const body = typeof req.body === "string" ? JSON.parse(req.body) : req.body;
        return {status:200, headers:{}, bodyText:JSON.stringify({...body, text:"MistyBerry · Connect"})};
      }
      if (method === "GET" && path === "/operations") {
        return {
          status: 200,
          headers: { "content-type": "application/json" },
          bodyText: JSON.stringify({
            plans,
            procedures,
            procedureMetrics: procedures.flatMap(p => [
              {procedureId:p.id,version:p.version,engine:p.engine,dependency:p.dependency,path:"manual",
                samples:2,approved:2,rework:0,failed:0,elapsedMs:1000,tokens:null,costUsd:null},
              {procedureId:p.id,version:p.version,engine:p.engine,dependency:p.dependency,path:"compare",
                samples:1,approved:1,rework:0,failed:0,elapsedMs:500,tokens:null,costUsd:null},
            ]),
            resumable: turns.filter(item => item.role === "user").map(item => item.turnId),
            reviews: [],
            turns: [],
            samples: overview.modulators.map(m => ({
              key: m.key, value: m.value, minute: Math.floor(now / 60000),
            })),
          }),
        };
      }
      if (method === "POST" && path === "/plans") {
        const body = (typeof req.body === "string" ? JSON.parse(req.body) : req.body) as {
          action:string; procedureId?:string; version?:number; workspace:string; engine:string; goal:string; replan?:boolean;
        };
        const item = procedures.find(p => p.id === body.procedureId && p.version === body.version);
        if (body.action === "draft") {
          const reused = procedures.some(p => p.workspace === body.workspace && p.engine === body.engine && p.template === body.goal && p.stage === "enabled");
          plans.unshift({id: String(Date.now()), workspace:body.workspace,goal:body.goal,engine:body.engine,
            path:body.replan ? "replan" : reused ? "reuse" : "manual", stage:"closed",step:0});
        } else if (!item) {
          return { status: 409, headers: {}, bodyText: "" };
        } else if (body.action === "forget") {
          procedures.splice(procedures.indexOf(item),1);
        } else {
          item.stage = body.action === "enable" ? "enabled" : "paused";
          item.reason = body.action === "correct" ? "corrected" : item.stage;
        }
        return { status: 204, headers: {}, bodyText: "" };
      }
      if (method === "GET" && path.startsWith("/overview")) {
        return {
          status: 200,
          headers: { "content-type": "application/json" },
          bodyText: JSON.stringify({
            ...overview, turns: turns.filter(item => item.conversationId === overview.activeConversation.conversationId),
          }),
        };
      }
      if (method === "GET" && path === "/memories") {
        return { status:200,headers:{},bodyText:JSON.stringify(overview.memories) };
      }
      if (method === "POST" && path === "/memories") {
        const body = (typeof req.body === "string" ? JSON.parse(req.body) : req.body) as MindMemoryItemDto & { action:string; expectedVersion?: number };
        const previous = overview.memories.find(m => m.memoryId === body.memoryId);
        if (body.memoryId && (!previous || body.expectedVersion !== previous.version)) {
          return {status:409,headers:{},bodyText:""};
        }
        const current = overview.memories.find(m => m.status === "active" && m.projectId === body.projectId &&
          m.purpose === body.purpose && m.title === body.title);
        const conflict = !previous && current;
        const target = body.action === "confirm" ? current : previous;
        const item: MindMemoryItemDto = { ...body, sourceRef:"manual-crystal", memoryId: target?.memoryId ?? "preview-" + Date.now(),
          conflictWith: conflict ? current.memoryId : undefined, status: conflict ? "pending" : "active",
          evidenceCount:1, version: (target?.version ?? 0)+1, updatedAtMs:Date.now() };
        overview.memories = overview.memories.filter(m => m !== previous && m !== target);
        overview.memories.unshift(item);
        return { status: 201, headers: {}, bodyText: JSON.stringify(item) };
      }
      if (method === "DELETE" && path.startsWith("/memories/")) {
        const [route, query] = path.split("?", 2);
        const id = decodeURIComponent(route?.slice("/memories/".length) ?? "");
        const version = new URLSearchParams(query).get("version");
        const current = overview.memories.find(item => item.memoryId === id);
        if (!current) return { status: 404, headers: {}, bodyText: "" };
        if (version !== null && version !== String(current.version)) {
          return { status: 409, headers: {}, bodyText: "" };
        }
        overview.memories = overview.memories.filter(item => item !== current && item.conflictWith !== id);
        return { status: 204, headers: {}, bodyText: "" };
      }
      if (method === "POST" && path.startsWith("/soma/")) {
        const body = (typeof req.body === "string" ? JSON.parse(req.body) : req.body) as {
          modulatorKey?: string; severityStep?: number;
        };
        const meter = overview.modulators.find(item => item.key === body.modulatorKey);
        if (meter && path === "/soma/ground" && meter.tareable) {
          Object.assign(meter, { value: 0, percent: 0, statusCode: "grounded" });
        }
        return { status: 200, headers: {}, bodyText: JSON.stringify({
          outcome: meter ? "grounded" : (body.severityStep ?? 0) >= 3 ? "threshold" : "below",
          modulators: overview.modulators, physicalGate: overview.physicalGate,
        }) };
      }
      if (method === "PUT" && path === "/persona") {
        const change = typeof req.body === "string" ? JSON.parse(req.body) as Partial<MindOverviewResponse["persona"]> : req.body;
        Object.assign(overview.persona, change);
        return { status: 200, headers: {}, bodyText: JSON.stringify(overview.persona) };
      }
      if (method === "POST" && path === "/conversations") {
        const conv = { ...overview.activeConversation, conversationId: "preview-" + Date.now(), title: "新会话" };
        overview.activeConversation = conv;
        overview.conversations.unshift(conv);
        return { status: 201, headers: {}, bodyText: JSON.stringify(conv) };
      }
      if (method === "GET" && path.endsWith("/turns")) {
        const id = path.split("/")[2];
        const conv = overview.conversations.find(c => c.conversationId === id);
        if (conv) overview.activeConversation = conv;
        return { status: 200, headers: {}, bodyText: JSON.stringify(turns.filter(item => item.conversationId === id)) };
      }
      if (method === "POST" && path === "/turns") {
        const bodyObj = (typeof req.body === "string" ? JSON.parse(req.body || "{}") : req.body ?? {}) as {
          text?:string;
          projectId?: string;
          inputModality?: "text" | "voice";
        };
        const userTurn: MindTurnDto = {
          turnId: `turn_u_${Date.now()}`,
          conversationId: overview.activeConversation.conversationId,
          projectId:bodyObj.projectId,
          role: "user",
          inputModality: bodyObj.inputModality ?? "text",
          content: bodyObj.text ?? "",
          screenCards: [],
          references: [],
          brainCoreUsed: overview.persona.brainCoreMode,
          tokenCount: 0,
          costDecimal: "0",
          durationMs: 0,
          createdAtMs: Date.now(),
        };
        const assistantTurn: MindTurnDto = {
          turnId: `turn_a_${Date.now() + 1}`,
          conversationId: overview.activeConversation.conversationId,
          projectId:bodyObj.projectId,
          role: "assistant",
          inputModality: bodyObj.inputModality ?? "text",
          content: /白板|任务|board/i.test(userTurn.content)
            ? "预览白板中有两项任务待处理，分别是核对本周发布清单和整理产品截图。"
            : /照片|相册|photo/i.test(userTurn.content)
              ? "相册预览中找到了 3 张照片。本地预览使用示例数据，没有访问你的图库。"
              : "当前示例主机的 CPU 占用率为 16.4%，可用内存为 12,480 MiB。主脑正在待命。",
          spokenBrief: "已收到指令，当前燃值充沛，随时可铺开桌面协同执行。",
          screenCards: [],
          references: [],
          brainCoreUsed: "offline",
          tokenCount: 24,
          costDecimal: "0",
          durationMs: 42,
          createdAtMs: Date.now() + 1,
        };
        turns.push(userTurn, assistantTurn);
        return {
          status: 200,
          headers: { "content-type": "application/json" },
          bodyText: JSON.stringify({
            conversation: overview.activeConversation,
            userTurn,
            assistantTurn,
            preludeRequired: false,
            curfewSuppressedAudio: false,
            modulators: overview.modulators,
            physicalGate: overview.physicalGate,
          }),
        };
      }
      return {
        status: 200,
        headers: { "content-type": "application/json" },
        bodyText: JSON.stringify(overview),
      };
    },
  };

  return { handlers };
}

// Isolated DEV host has no stream-ticket issuer. Exercise the same frame renderer locally.
export async function* previewFrames(
  text: string,
  run: () => Promise<MindTurnResultResponse>,
  signal: AbortSignal,
): AsyncGenerator<MindStreamFrameDto> {
  const wait = async (ms: number) => {
    await new Promise<void>(resolve => window.setTimeout(resolve, ms));
    signal.throwIfAborted();
  };
  for (const tool of ["media.search", "board.workspaces.match"] as const) {
    if (!(tool === "media.search" ? /照片|相册|photo/i : /白板|任务|board/i).test(text)) continue;
    yield { type: "tool", tool, phase: "running" };
    await wait(1300);
    yield { type: "tool", tool, phase: "success" };
  }
  const result = await run();
  for (const part of result.assistantTurn.content.match(/.{1,3}/gu) ?? []) {
    await wait(70);
    yield { type: "delta", deltaText: part };
  }
  yield { type: "done", result };
}
