import type {
  DesktopAppBackendResponse,
  DesktopAppBackendWireRequest,
  DesktopMethod,
} from "@harbor/desktop-sdk";
import type { MindOverviewResponse, MindTurnDto } from "./types";

export function createMindPreviewBackend() {
  const now = Date.now();
  const turns: MindTurnDto[] = [
    {
      turnId: "turn_welcome",
      conversationId: "conv_preview",
      role: "assistant",
      inputModality: "text",
      content:
        "硅基星冕工作台已就绪。支持直接在下方输入框打字交流、拖入桌面文件或窗口芯片，或点击麦克风开启全双工语音对话。",
      spokenBrief: "硅基星冕已就绪，支持文字输入与语音对话。",
      screenCards: [
        {
          cardId: "card_split_1",
          cardType: "diff",
          title: "研发双屏验收台 · Harbor Code + Agent",
          summary: "鉴权模块烙印阻抗 41%，已在隔离工作树完成补丁验证，点击可一键铺开双屏验收。",
          badge: "Worktree Verified",
          choreographyJson:
            '{"steps":[{"appId":"harbor-code","slot":"left"},{"appId":"harbor-agent","slot":"right","focus":true}],"rollbackOnFailure":true}',
          targetAppId: "harbor-code",
          metrics: ["ScarImpedance 41%", "+48 / -12"],
        },
      ],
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
    username: "harbor",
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

  const handlers: Partial<
    Record<DesktopMethod, (params: unknown) => unknown | Promise<unknown>>
  > = {
    "appBackend.request": async (raw: unknown): Promise<DesktopAppBackendResponse> => {
      const req = (raw ?? {}) as DesktopAppBackendWireRequest;
      const method = (req.method ?? "GET").toUpperCase();
      const path = req.path ?? "/";
      if (method === "GET" && path.startsWith("/overview")) {
        return {
          status: 200,
          headers: { "content-type": "application/json" },
          bodyText: JSON.stringify(overview),
        };
      }
      if (method === "POST" && path === "/turns") {
        const bodyObj =
          typeof req.body === "string"
            ? (JSON.parse(req.body || "{}") as {
                text?: string;
                inputModality?: "text" | "voice";
              })
            : ((req.body ?? {}) as { text?: string; inputModality?: "text" | "voice" });
        const userTurn: MindTurnDto = {
          turnId: `turn_u_${Date.now()}`,
          conversationId: overview.activeConversation.conversationId,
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
          role: "assistant",
          inputModality: bodyObj.inputModality ?? "text",
          content: `已收到你的${bodyObj.inputModality === "voice" ? "语音" : "文字"}指令：“${bodyObj.text ?? ""}”。当前燃值 86%，已准备好协同执行。`,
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
