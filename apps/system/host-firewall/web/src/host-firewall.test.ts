import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import {
  dispatchHostFirewall,
  encodeAppIntent,
  type DesktopHostFirewall,
  type DesktopHostFirewallApplyResult,
  type DesktopHostFirewallState,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import {
  computeSudoRemainingSeconds,
  executeWithSudoAutoElevation,
  formatCountdownMmSs,
  isUserCancelledError,
} from "./host-firewall/api";
import { createDefaultScenarioParams } from "./host-firewall/definitions/constants";
import {
  computeCountdownProgress,
  createIdleCountdownState,
  recoverCountdownFromState,
  startCountdownFromApply,
  tickCountdown,
} from "./host-firewall/definitions/countdown";
import {
  buildClientHumanSummary,
  buildMutationInput,
  cloneDraftChains,
  compilePreviewRawSpec,
  computeFirewallDiff,
  createEmptyRuleForm,
  createPrefilledRuleForm,
  editorFormToRuleRow,
  formatBytes,
  formatPacketCount,
  formatPolicyLabel,
  formatProtectionBadgeText,
  normalizeStateToDraftChains,
  parseFirewallPrefillIntent,
  reindexChainRules,
  ruleRowToEditorForm,
  validateRuleEditorForm,
} from "./host-firewall/definitions/formatters";
import {
  measureChain,
  sameConfiguration,
  verdict,
  formatRate,
} from "./host-firewall/definitions/traffic";
import { applyPresetToChains, buildScenarioPresetRules } from "./host-firewall/definitions/presets";

function createSampleServerState(
  overrides: Partial<DesktopHostFirewallState> = {},
): DesktopHostFirewallState {
  return {
    hostAgentConnected: true,
    available: true,
    backend: "iptables",
    canManage: true,
    protectedPorts: [22, 2222, 8080, 8081],
    managementClientIp: "10.99.0.5",
    preservedTables: ["nat", "mangle"],
    preservedChains: ["FORWARD", "DOCKER", "DOCKER-USER"],
    pendingRollback: {
      active: false,
      rollbackToken: null,
      expiresAt: null,
      remainingSeconds: 0,
    },
    chains: [
      {
        name: "INPUT",
        table: "filter",
        policy: "ACCEPT",
        packets: 120,
        bytes: 9840,
        editable: true,
        rules: [
          {
            id: "INPUT-1",
            chain: "INPUT",
            index: 1,
            target: "ACCEPT",
            protocol: "all",
            source: null,
            destination: null,
            inInterface: "lo",
            outInterface: null,
            sourcePorts: null,
            destinationPorts: null,
            connectionStates: [],
            comment: null,
            rawSpec: "-A INPUT -i lo -j ACCEPT",
            packets: 450,
            bytes: 36800,
            editable: true,
            protected: true,
            humanSummary: "允许 本机回环接口 (lo) 全部通信",
          },
          {
            id: "INPUT-2",
            chain: "INPUT",
            index: 2,
            target: "ACCEPT",
            protocol: "tcp",
            source: null,
            destination: null,
            inInterface: null,
            outInterface: null,
            sourcePorts: null,
            destinationPorts: "22",
            connectionStates: [],
            comment: "SSH 运维",
            rawSpec: '-A INPUT -p tcp --dport 22 -m comment --comment "SSH 运维" -j ACCEPT',
            packets: 88,
            bytes: 7200,
            editable: true,
            protected: false,
            humanSummary: "允许 任意来源 访问 TCP 22 端口 — SSH 运维",
          },
          {
            id: "INPUT-3",
            chain: "INPUT",
            index: 3,
            target: "DROP",
            protocol: "tcp",
            source: null,
            destination: null,
            inInterface: null,
            outInterface: null,
            sourcePorts: null,
            destinationPorts: "25",
            connectionStates: [],
            comment: null,
            rawSpec: "-A INPUT -p tcp --dport 25 -m limit --limit 5/min -j DROP",
            packets: 12,
            bytes: 720,
            editable: false,
            protected: false,
            humanSummary: "拦截 任意来源 访问 TCP 25 端口",
          },
        ],
      },
      {
        name: "FORWARD",
        table: "filter",
        policy: "DROP",
        packets: 0,
        bytes: 0,
        editable: false,
        rules: [],
      },
      {
        name: "OUTPUT",
        table: "filter",
        policy: "ACCEPT",
        packets: 320,
        bytes: 48000,
        editable: true,
        rules: [],
      },
    ],
    ...overrides,
  };
}

describe("平民化场景向导模板转换 (presets)", () => {
  it("放行 Web 服务生成 TCP 80,443 多端口允许规则", () => {
    const params = createDefaultScenarioParams();
    const outcome = buildScenarioPresetRules("web-services", params);

    expect(outcome.validationError).toBeUndefined();
    expect(outcome.targetChain).toBe("INPUT");
    expect(outcome.placement).toBe("append");
    expect(outcome.rules).toHaveLength(1);
    expect(outcome.rules[0]?.destinationPorts).toBe("80,443");
    expect(outcome.rules[0]?.humanSummary).toContain("TCP 80,443 端口");
    expect(outcome.rules[0]?.rawSpec).toContain("-p tcp -m multiport --dports 80,443");
    expect(outcome.rules[0]?.rawSpec).toContain("-j ACCEPT");
  });

  it("仅允许指定内网/VPN 网段访问端口：生成放行内网与拦截其余来源两条有序规则", () => {
    const params = {
      ...createDefaultScenarioParams(),
      subnetCidr: "10.99.0.0/24",
      targetPort: "5432",
      protocol: "tcp" as const,
      dropOtherSources: true,
    };
    const outcome = buildScenarioPresetRules("subnet-port", params);

    expect(outcome.validationError).toBeUndefined();
    expect(outcome.rules).toHaveLength(2);
    expect(outcome.rules[0]?.target).toBe("ACCEPT");
    expect(outcome.rules[0]?.source).toBe("10.99.0.0/24");
    expect(outcome.rules[0]?.humanSummary).toContain("允许 10.99.0.0/24 访问 TCP 5432 端口");
    expect(outcome.rules[1]?.target).toBe("DROP");
    expect(outcome.rules[1]?.source).toBeNull();
    expect(outcome.rules[1]?.humanSummary).toContain("拦截 任意来源 访问 TCP 5432 端口");
  });

  it("封禁可疑 IP 或网段：置顶插入 INPUT 第 1 位并重排后续序号", () => {
    const drafts = normalizeStateToDraftChains(createSampleServerState());
    const params = {
      ...createDefaultScenarioParams(),
      suspiciousSource: "198.51.100.42",
      suspiciousPorts: "",
    };
    const outcome = buildScenarioPresetRules("block-ip", params);
    const { chains, addedCount } = applyPresetToChains(drafts, outcome);

    expect(addedCount).toBe(1);
    const input = chains.find((c) => c.name === "INPUT")!;
    expect(input.rules).toHaveLength(4);
    expect(input.rules[0]?.index).toBe(1);
    expect(input.rules[0]?.target).toBe("DROP");
    expect(input.rules[0]?.source).toBe("198.51.100.42");
    expect(input.rules[1]?.id).toBe("INPUT-1");
    expect(input.rules[1]?.index).toBe(2);
  });

  it("基础回包与本机回环防护：置顶补齐且对既有 lo 规则自动幂等去重", () => {
    const drafts = normalizeStateToDraftChains(createSampleServerState());
    const outcome = buildScenarioPresetRules("loopback-established", createDefaultScenarioParams());
    // Replace comment on sample Preset check: sample server state has `-A INPUT -i lo -j ACCEPT` without comment,
    // while repeating the same preset twice must deduplicate 100%
    const firstPass = applyPresetToChains(drafts, outcome);
    expect(firstPass.addedCount).toBe(2);

    const secondPass = applyPresetToChains(firstPass.chains, outcome);
    expect(secondPass.addedCount).toBe(0);
  });

  it("限制 Docker 映射端口外部直连：生成写入 DOCKER-USER 链的三段式防护规则", () => {
    const drafts = normalizeStateToDraftChains(createSampleServerState());
    const params = {
      ...createDefaultScenarioParams(),
      dockerAllowedSubnet: "10.99.0.0/24",
      dockerExternalInterface: "eth0",
      dockerContainerPorts: "3306,6379",
    };
    const outcome = buildScenarioPresetRules("docker-user-restrict", params);
    expect(outcome.validationError).toBeUndefined();
    expect(outcome.targetChain).toBe("DOCKER-USER");
    expect(outcome.rules).toHaveLength(3);

    const { chains, addedCount } = applyPresetToChains(drafts, outcome);
    expect(addedCount).toBe(3);
    const dockerChain = chains.find((c) => c.name === "DOCKER-USER")!;
    expect(dockerChain.rules[0]?.connectionStates).toEqual(["RELATED", "ESTABLISHED"]);
    expect(dockerChain.rules[1]?.source).toBe("10.99.0.0/24");
    expect(dockerChain.rules[2]?.target).toBe("DROP");
    expect(dockerChain.rules[2]?.inInterface).toBe("eth0");
    expect(dockerChain.rules[2]?.rawSpec).toContain("-A DOCKER-USER -i eth0");
  });

  it("对非法 CIDR 网段或超界端口返回明确中文校验提示", () => {
    const badCidr = buildScenarioPresetRules("subnet-port", {
      ...createDefaultScenarioParams(),
      subnetCidr: "999.999.1.1/99",
    });
    expect(badCidr.validationError).toContain("CIDR");

    const badPort = buildScenarioPresetRules("subnet-port", {
      ...createDefaultScenarioParams(),
      subnetCidr: "10.99.0.0/24",
      targetPort: "9000:8000",
    });
    expect(badPort.validationError).toContain("端口");
  });
});

describe("白话规则格式化、原始语法与表单校验 (formatters)", () => {
  it("准确生成回环、已建立回包、排除网段、ICMP 与出站规则的中文白话摘要", () => {
    expect(
      buildClientHumanSummary({
        chain: "INPUT",
        target: "ACCEPT",
        inInterface: "lo",
      }),
    ).toBe("允许 本机回环接口 (lo) 全部通信");

    expect(
      buildClientHumanSummary({
        chain: "INPUT",
        target: "ACCEPT",
        connectionStates: ["RELATED", "ESTABLISHED"],
      }),
    ).toBe("允许 已建立或关联的连接回包");

    expect(
      buildClientHumanSummary({
        chain: "INPUT",
        target: "REJECT",
        protocol: "tcp",
        source: "! 10.99.0.0/24",
        destinationPorts: "8080",
        comment: "办公网隔离",
      }),
    ).toBe("拒绝 除 10.99.0.0/24 以外的来源 访问 TCP 8080 端口 — 办公网隔离");

    expect(
      buildClientHumanSummary({
        chain: "INPUT",
        target: "DROP",
        protocol: "icmp",
      }),
    ).toBe("拦截 任意来源 发送 ICMP Ping 与控制报文");

    expect(
      buildClientHumanSummary({
        chain: "OUTPUT",
        target: "DROP",
        protocol: "tcp",
        destination: "198.51.100.10",
        destinationPorts: "445",
      }),
    ).toBe("拦截 出站访问 198.51.100.10 TCP 445 端口");

    expect(
      compilePreviewRawSpec({
        chain: "INPUT",
        target: "ACCEPT",
        protocol: "tcp",
        source: "10.99.0.0/24",
        destinationPorts: "80,443",
        comment: "Web 入口",
      }),
    ).toBe(
      '-A INPUT -s 10.99.0.0/24 -p tcp -m multiport --dports 80,443 -m comment --comment "Web 入口" -j ACCEPT',
    );
  });

  it("支持可视化表单与规则行无损双向转换并校验输入边界", () => {
    const form = {
      ...createEmptyRuleForm("INPUT"),
      target: "ACCEPT" as const,
      protocol: "tcp" as const,
      destinationPorts: "8000:8010",
      sourceMode: "except" as const,
      sourceAddress: "192.168.10.0/24",
      comment: "灰度测试区间",
    };

    expect(validateRuleEditorForm(form)).toEqual({});

    const row = editorFormToRuleRow(form);
    expect(row.source).toBe("! 192.168.10.0/24");
    expect(row.rawSpec).toBe(
      "-A INPUT ! -s 192.168.10.0/24 -p tcp --dport 8000:8010 -m comment --comment 灰度测试区间 -j ACCEPT",
    );

    const roundtrip = ruleRowToEditorForm(row);
    expect(roundtrip.sourceMode).toBe("except");
    expect(roundtrip.sourceAddress).toBe("192.168.10.0/24");
    expect(roundtrip.destinationPorts).toBe("8000:8010");
    expect(roundtrip.comment).toBe("灰度测试区间");

    const invalidForm = {
      ...form,
      protocol: "icmp" as const,
      destinationPorts: "80",
      sourceAddress: "not-an-ip",
    };
    const errors = validateRuleEditorForm(invalidForm);
    expect(errors.destinationPorts).toBeTruthy();
    expect(errors.sourceAddress).toBeTruthy();
  });

  it("格式化流量字节与命中数据包计数供 tabular-nums 展示", () => {
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(1536)).toBe("1.50 KB");
    expect(formatBytes(10485760)).toBe("10.0 MB");
    expect(formatPacketCount(942)).toBe("942");
    expect(formatPacketCount(24500)).toBe("24.5K");
    expect(formatPolicyLabel("DOCKER-USER", null, false)).toContain("未启用 Docker");
  });
});

describe("防自锁死提示、Diff 对比与 SDK 协议闭合校验", () => {
  it("保护信息仅显示实际管理 IP 和后端返回的管理端口", () => {
    const state = createSampleServerState();
    const badge = formatProtectionBadgeText(state);

    expect(badge).toContain("预检管理连接");
    expect(badge).toContain("IP 10.99.0.5");
    expect(badge).toContain("管理端口 22/2222/8080/8081");
    expect(formatProtectionBadgeText({ ...state, protectedPorts: [] })).not.toContain("22");
  });

  it("准确计算默认策略变更、规则增删改与优先级重排，并通过 SDK dispatchHostFirewall 严格校验", async () => {
    const baseline = normalizeStateToDraftChains(createSampleServerState());
    // Ensure all 4 primary chains exist even when DOCKER-USER was absent from host
    expect(baseline.map((c) => c.name)).toEqual(["INPUT", "DOCKER-USER", "FORWARD", "OUTPUT"]);

    const draft = cloneDraftChains(baseline);
    const input = draft.find((c) => c.name === "INPUT")!;
    input.policy = "DROP";

    // Swap rule 1 and rule 2 (reorder), and add a new Web rule
    const swapped = [input.rules[1]!, input.rules[0]!, input.rules[2]!];
    const webPreset = buildScenarioPresetRules("web-services", createDefaultScenarioParams());
    input.rules = reindexChainRules([...swapped, ...webPreset.rules], "INPUT");

    const diff = computeFirewallDiff(baseline, draft);
    expect(diff.hasChanges).toBe(true);
    expect(diff.policyChanges).toEqual([{ chain: "INPUT", before: "ACCEPT", after: "DROP" }]);
    expect(diff.reorderedChains).toEqual(["INPUT"]);
    expect(diff.ruleChanges.some((r) => r.kind === "added")).toBe(true);

    const mutation = buildMutationInput(draft, {
      ensureAntiLockout: true,
      timeoutSeconds: 30,
    });

    // Editable rules MUST omit rawSpec so backend compiles structured fields;
    // Non-editable complex rule INPUT-3 MUST retain rawSpec verbatim!
    const inputMutation = mutation.chains.find((c) => c.name === "INPUT")!;
    const editableSshRule = inputMutation.rules.find((r) => r.id === "INPUT-2")!;
    const complexRawRule = inputMutation.rules.find((r) => r.id === "INPUT-3")!;
    expect(editableSshRule.rawSpec).toBeUndefined();
    expect(complexRawRule.rawSpec).toBe(
      "-A INPUT -p tcp --dport 25 -m limit --limit 5/min -j DROP",
    );

    // Validate directly through SDK host protocol dispatcher!
    const previewSpy = vi.fn().mockResolvedValue({
      valid: true,
      antiLockoutPassed: true,
      warnings: [],
      blockingReasons: [],
      humanSummaries: [],
      compiledRestoreText: "*filter\nCOMMIT\n",
    });
    const capability: DesktopHostFirewall = {
      state: vi.fn(),
      preview: previewSpy,
      apply: vi.fn(),
      confirm: vi.fn(),
      rollback: vi.fn(),
    };

    await dispatchHostFirewall("hostFirewall.preview", { input: mutation }, capability);
    expect(previewSpy).toHaveBeenCalledTimes(1);
  });
});

describe("30 秒防锁死倒计时确认状态机与 Sudo 自动提权 (countdown & api)", () => {
  it("apply 成功后立即启动 30 秒实时倒计时，随时间推进更新进度并在超时后标记 expired", () => {
    const baseNow = Date.parse("2026-12-20T00:30:00.000Z");
    const applyResult: DesktopHostFirewallApplyResult = {
      applied: true,
      rollbackToken: "fw_tok_987654",
      expiresAt: "2026-12-20T00:30:30.000Z",
      timeoutSeconds: 30,
      warnings: [],
      state: createSampleServerState({
        pendingRollback: {
          active: true,
          rollbackToken: "fw_tok_987654",
          expiresAt: "2026-12-20T00:30:30.000Z",
          remainingSeconds: 30,
        },
      }),
    };

    let snap = startCountdownFromApply(applyResult, baseNow);
    expect(snap.open).toBe(true);
    expect(snap.active).toBe(true);
    expect(snap.remainingSeconds).toBe(30);
    expect(snap.rollbackToken).toBe("fw_tok_987654");
    expect(computeCountdownProgress(snap)).toBe(1);

    // After 15 seconds
    snap = tickCountdown(snap, baseNow + 15_000);
    expect(snap.remainingSeconds).toBe(15);
    expect(computeCountdownProgress(snap)).toBe(0.5);

    // After 30 seconds -> auto-rollback expired state
    snap = tickCountdown(snap, baseNow + 30_200);
    expect(snap.remainingSeconds).toBe(0);
    expect(snap.active).toBe(false);
    expect(snap.expired).toBe(true);
    expect(computeCountdownProgress(snap)).toBe(0);
  });

  it("页面打开检测到服务端存在活跃 pendingRollback 时自动恢复弹出确认框", () => {
    const baseNow = Date.parse("2026-12-20T01:00:00.000Z");
    const pendingState = createSampleServerState({
      pendingRollback: {
        active: true,
        rollbackToken: null,
        expiresAt: "2026-12-20T01:00:22.000Z",
        remainingSeconds: 22,
      },
    });

    const recovered = recoverCountdownFromState(pendingState, "cached_token_abc", baseNow);
    expect(recovered.open).toBe(true);
    expect(recovered.recoveredFromServer).toBe(true);
    expect(recovered.remainingSeconds).toBe(22);
    expect(recovered.rollbackToken).toBe("cached_token_abc");

    const idleState = createSampleServerState();
    expect(recoverCountdownFromState(idleState, null, baseNow)).toEqual(createIdleCountdownState());
  });

  it("未提权或服务端返回 403 sudo_elevation_required 时自动引导 Sudo 提权并无缝重试", async () => {
    const elevatedStatus: DesktopSudoStatus = {
      allowSudo: true,
      isSuperAdmin: true,
      elevated: true,
      elevatedUntil: "2026-12-20T01:15:00.000Z",
      remainingSeconds: 900,
      requireMfa: false,
      hostAgentConnected: true,
    };

    expect(
      computeSudoRemainingSeconds(elevatedStatus, Date.parse("2026-12-20T01:10:00.000Z")),
    ).toBe(300);
    expect(formatCountdownMmSs(300)).toBe("05:00");

    let attempts = 0;
    const requestElevation = vi.fn().mockResolvedValue(elevatedStatus);
    const result = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => true,
      requestElevation,
      reason: "应用防火墙规则",
      operation: async () => {
        attempts += 1;
        if (attempts === 1) {
          throw Object.assign(new Error("需要 Sudo 提权"), {
            code: "sudo_elevation_required",
            status: 403,
          });
        }
        return "ok";
      },
    });

    expect(result).toBe("ok");
    expect(attempts).toBe(2);
    expect(requestElevation).toHaveBeenCalledTimes(1);
    expect(isUserCancelledError({ code: "USER_CANCELLED" })).toBe(true);
  });
});

describe("跨应用 prefill-firewall-port Intent 预填与 UI 设计规范守卫", () => {
  it("解析 prefill-firewall-port 意图并自动生成允许放行 (ACCEPT)、匹配端口与协议的新增规则表单模型", () => {
    const tcpParams = encodeAppIntent({
      intent: "prefill-firewall-port",
      port: 3000,
      protocol: "tcp",
    });
    const parsedTcp = parseFirewallPrefillIntent(tcpParams);
    expect(parsedTcp).toEqual({
      intent: "prefill-firewall-port",
      port: 3000,
      protocol: "tcp",
    });

    const tcpForm = createPrefilledRuleForm(parsedTcp!);
    expect(tcpForm.chain).toBe("INPUT");
    expect(tcpForm.target).toBe("ACCEPT");
    expect(tcpForm.protocol).toBe("tcp");
    expect(tcpForm.destinationPorts).toBe("3000");
    expect(tcpForm.servicePreset).toBe("custom");
    expect(validateRuleEditorForm(tcpForm)).toEqual({});

    const compiledTcpRow = editorFormToRuleRow(tcpForm);
    expect(compiledTcpRow.rawSpec).toBe("-A INPUT -p tcp --dport 3000 -j ACCEPT");
    expect(compiledTcpRow.humanSummary).toContain("允许");
    expect(compiledTcpRow.humanSummary).toContain("TCP 3000");

    const udpParams = encodeAppIntent({
      intent: "prefill-firewall-port",
      port: 51820,
      protocol: "udp",
    });
    const parsedUdp = parseFirewallPrefillIntent(udpParams);
    expect(parsedUdp).toEqual({
      intent: "prefill-firewall-port",
      port: 51820,
      protocol: "udp",
    });

    const udpForm = createPrefilledRuleForm(parsedUdp!);
    expect(udpForm.target).toBe("ACCEPT");
    expect(udpForm.protocol).toBe("udp");
    expect(udpForm.destinationPorts).toBe("51820");
    expect(validateRuleEditorForm(udpForm)).toEqual({});
    expect(editorFormToRuleRow(udpForm).rawSpec).toBe("-A INPUT -p udp --dport 51820 -j ACCEPT");

    // Known service port (e.g. TCP 80) maps cleanly to servicePreset while keeping port 80 & ACCEPT
    const httpForm = createPrefilledRuleForm({ port: 80, protocol: "tcp" });
    expect(httpForm.target).toBe("ACCEPT");
    expect(httpForm.protocol).toBe("tcp");
    expect(httpForm.destinationPorts).toBe("80");
    expect(httpForm.servicePreset).toBe("http");

    // Unrelated or malformed intents return null
    expect(
      parseFirewallPrefillIntent(encodeAppIntent({ intent: "focus-port", port: 8080 })),
    ).toBeNull();
    expect(
      parseFirewallPrefillIntent({ intent: "prefill-firewall-port", port: 99999, protocol: "tcp" }),
    ).toBeNull();
    expect(parseFirewallPrefillIntent(undefined)).toBeNull();
  });

  it("在全部 .vue 与 .css 文件中保持 0 硬编码颜色与 0 重复 <h1> 标题", () => {
    const srcRoot = fileURLToPath(new URL(".", import.meta.url));
    const uiFiles: string[] = [];
    const walk = (dir: string): void => {
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = resolve(dir, entry.name);
        if (entry.isDirectory()) {
          walk(full);
        } else if (entry.name.endsWith(".vue") || entry.name.endsWith(".css")) {
          uiFiles.push(full);
        }
      }
    };
    walk(srcRoot);
    expect(uiFiles.length).toBeGreaterThanOrEqual(6);

    const forbiddenColorPattern = /#[0-9a-fA-F]{3,8}\b|\brgba?\s*\(|\bhsla?\s*\(/;
    for (const filePath of uiFiles) {
      const content = readFileSync(filePath, "utf8");
      expect(content, `Hardcoded color found in ${filePath}`).not.toMatch(forbiddenColorPattern);
      expect(content, `In-page toast found in ${filePath}`).not.toMatch(
        /FeedbackToast|useToastFeedback/,
      );
      expect(content, `In-page alert/banner class found in ${filePath}`).not.toMatch(
        /hf-alert-banner|class="[^"]*\bbanner\b/,
      );
      if (filePath.endsWith(".vue")) {
        expect(content, `Redundant <h1> header found in ${filePath}`).not.toMatch(/<h1[\s>]/i);
      }
    }
    const appVue = readFileSync(resolve(srcRoot, "host-firewall/HostFirewallApp.vue"), "utf8");
    expect(appVue).toContain("AppSidebarLayout");
  });
});

describe("MistyBerry FW 规则命中流量", () => {
  it("按真实时间差换算速率，合计 DROP / REJECT 并排除跳转和默认策略", () => {
    const before = createSampleServerState().chains[0]!;
    const blocked = before.rules[2]!;
    before.rules.push(
      { ...blocked, id: "INPUT-4", target: "REJECT" },
      { ...blocked, id: "INPUT-5", target: "RETURN" },
    );
    const after = structuredClone(before);
    after.bytes += 42000;
    for (const rule of after.rules) {
      rule.bytes += 1200;
      rule.packets += 6;
    }
    const point = measureChain(before, after, 6000, 7000);
    expect(point?.allow).toEqual({ bytes: 400, packets: 2 });
    expect(point?.block).toEqual({ bytes: 400, packets: 2 });
    expect(point?.rules.get("INPUT-5")).toEqual({ bytes: 200, packets: 1 });
    expect(verdict("DOCKER")).toBe("other");
    expect(sameConfiguration([before], [after])).toBe(true);
    expect(formatRate(0.25)).toBe("<1 B/s");
  });
  it("计数器重置、采样中断或相同序号换成另一条规则时不连接两段数据", () => {
    const before = createSampleServerState().chains[0]!;
    const after = structuredClone(before);
    expect(measureChain(before, after, 0, 0)).toBeUndefined();
    expect(measureChain(before, after, 30000, 30000)).toBeUndefined();
    after.rules[0]!.bytes = 0;
    expect(measureChain(before, after, 5000, 5000)).toBeUndefined();
    after.rules[0]!.bytes = 200000;
    after.rules[0]!.rawSpec = "-A INPUT -p tcp --dport 80 -j ACCEPT";
    expect(sameConfiguration([before], [after])).toBe(false);
    expect(measureChain(before, after, 5000, 5000)).toBeUndefined();
  });
  it("策略变化、规则排序变化和权限变化都会使已有采样失效", () => {
    const chains = createSampleServerState().chains;
    const next = structuredClone(chains);
    next[0]!.policy = "DROP";
    expect(sameConfiguration(chains, next)).toBe(false);
    next[0]!.policy = "ACCEPT";
    next[0]!.rules.reverse();
    expect(sameConfiguration(chains, next)).toBe(false);
    next[0]!.rules.reverse();
    next[0]!.editable = false;
    expect(sameConfiguration(chains, next)).toBe(false);
  });
  it("只提交实际可编辑链，缺少链时不会合成默认放行请求", () => {
    const state = createSampleServerState();
    state.chains[0]!.editable = false;
    state.chains.push({ ...state.chains[0]!, name: "DOCKER-USER" });
    const chains = normalizeStateToDraftChains(state);
    expect(buildMutationInput(chains).chains.map((c) => c.name)).toEqual(["OUTPUT"]);
    expect(() => buildMutationInput(normalizeStateToDraftChains({ ...state, chains: [] }))).toThrow(
      "没有可修改",
    );
  });
  it("手动新增 TCP 规则必须给出端口或明确选择全部端口", () => {
    const form = {
      ...createEmptyRuleForm(),
      destinationPorts: "",
      servicePreset: "custom" as const,
    };
    expect(validateRuleEditorForm(form).destinationPorts).toContain("全部端口");
    expect(validateRuleEditorForm({ ...form, allPorts: true })).toEqual({});
    const tcp = editorFormToRuleRow({ ...form, allPorts: true });
    expect(ruleRowToEditorForm(tcp).allPorts).toBe(true);
  });
});
