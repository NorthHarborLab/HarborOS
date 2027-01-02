import type { LadderState, LadderChange, LadderImport, LadderSetInput } from "@mistyberry/desktop-sdk";
import type { DesktopPreviewOptions } from "@mistyberry/desktop-sdk/devtools";
export function previewData(): Pick<DesktopPreviewOptions, "permissions" | "handlers"> {
  const apps = [
    "Google Chrome",
    "Firefox",
    "Telegram",
    "Visual Studio Code",
    "Steam",
    "Spotify",
  ].map((name, i) => ({
    name,
    icon: "",
    path: [
      "/opt/google/chrome/chrome",
      "/usr/bin/firefox",
      "/opt/telegram/Telegram",
      "/usr/share/code/code",
      "/usr/bin/steam",
      "/usr/bin/spotify",
    ][i]!,
    processes: [8, 5, 1, 6, 2, 1][i]!,
  }));
  const nodes = ["香港 03", "东京 01", "新加坡 02", "洛杉矶 01"].map((name, i) => ({
    name,
    id: "node" + i,
    protocol: i === 0 ? "vless" : "ss",
    reality: i === 0,
    server: "node" + i + ".example.org",
    port: 443,
    subscription: "",
    available: true,
  }));
  const groups = ["香港自动", "美国自动"].map((name, i) => ({
    name,
    mode: "url-test" as const,
    members: [i ? "node3" : "node0"],
  }));
  const bindings = apps.map(({ path, name }, i) => ({
    path,
    name,
    outbound: ["香港自动", "node1", "node2", "美国自动", "DIRECT", "node1"][i]!,
  }));
  const state: LadderState = {
    version: 1,
    nodes,
    subscriptions: [],
    policy: {
      schema: 2,
      sets: [],
      groups,
      bindings,
      rules: [],
      settings: {
        tun: false,
        dns: true,
        fakeIp: true,
        ipv6: true,
        mixedPort: 17890,
        exclusions: [],
        resolver: "1.1.1.1",
        outbound: "香港自动",
      },
    },
    runtime: {
      installed: true,
      running: true,
      tun: false,
      conflict: "",
      message: "",
      pending: "",
      activeVersion: 1,
      apps,
      upload: 1000000,
      download: 6000000,
      delays: { node0: 32, node1: 68, node2: 73, node3: 142 },
      connections: apps.map(({ path }, i) => ({
        path,
        outbound: ["node0", "node1", "node2", "node3", "DIRECT", "node1"][i]!,
        id: String(i),
        network: "TCP",
        target: "example.org:443",
        rule: "ProcessPath",
        started: new Date().toISOString(),
        download: 1234,
        upload: 234,
      })),
    },
  };
  return {
    permissions: ["read", "manage", "network", "inspect"].map((x) => "host.ladder/" + x),
    handlers: {
      "hostLadder.state": () => state,
      "hostLadder.snapshot": () => {
        for (const [i, c] of state.runtime.connections.entries()) {
          const diff = Math.floor(((1.3 + Math.sin(Date.now() / 2000 + i)) * 1200000) / (i + 1));
          c.download += diff;
          c.upload += Math.floor(diff / 6);
          state.runtime.download += diff;
          state.runtime.upload += Math.floor(diff / 6);
        }
        return state.runtime;
      },
      "hostLadder.importNodes": (raw) => {
        const input = raw as LadderImport;
        if (!input.name && !input.subscription) throw new Error("开发预览仅演示订阅导入");
        const id = input.subscription || "preview-" + state.version;
        const old = state.subscriptions.find((x) => x.id === id);
        state.subscriptions = [
          ...state.subscriptions.filter((x) => x.id !== id),
          {
            id,
            name: old?.name ?? input.name,
            interval: old?.interval ?? input.interval,
            updated: new Date().toISOString(),
            traffic: "",
            report: {
              imported: 1,
              skipped: [
                {
                  location: "分享链接第 2 行",
                  name: "东京测试节点",
                  reason: "Reality 公钥格式无效",
                },
                { location: "分享链接第 3 行", name: "", reason: "SS 编码无效" },
              ],
            },
          },
        ];
        if (!old)
          state.nodes.push({ ...nodes[0]!, id: id + "-node", name: "预览节点", subscription: id });
        state.version++;
        return state;
      },
      "hostLadder.save": (input) => {
        state.policy = (input as LadderChange).policy;
        state.version++;
        return state;
      },
      "hostLadder.validate": () => ({
        outbound: "",
        dns: "",
        warnings: [],
        steps: state.policy.rules.map((r) => ({
          id: r.id ?? "",
          layer: 5,
          name: r.name,
          detail: r.conditions.map((c) => c.value).join("、"),
          status: r.enabled ? "预览" : "已停用",
          outbound: r.outbound,
        })),
      }),
      "hostLadder.evaluate": () => ({
        outbound: state.policy.settings.outbound,
        dns: "开发预览示例",
        warnings: [],
        steps: [
          {
            id: "default",
            name: "默认出口",
            layer: 8,
            detail: "开发预览示例",
            status: "命中",
            outbound: state.policy.settings.outbound,
          },
        ],
      }),
      "hostLadder.dnsPreview": () => ({
        description:
          "开发预览 · " + (state.policy.dnsPolicy?.servers[0] ?? state.policy.settings.resolver),
      }),
      "hostLadder.dnsTest": () => {
        throw new Error("开发预览不启动 DNS 服务");
      },
      "hostLadder.importSet": (raw) => {
        const input = raw as LadderSetInput;
        if (input.remote) throw new Error("开发预览不发起订阅下载");
        const entries = input.data.split("\n").filter(Boolean);
        state.policy.sets = [
          ...(state.policy.sets ?? []).filter((x) => x.id !== input.id),
          {
            ...input,
            kind: input.kind === "domain" ? "domain" : "ipcidr",
            id: input.id || "preview" + state.version,
            entries,
            added: entries.length,
            removed: 0,
            updated: new Date().toISOString(),
          },
        ];
        state.version++;
        return state;
      },
      "hostLadder.connections": () => state.runtime.connections,
      "hostLadder.logs": () => ["本地开发预览"],
      "hostLadder.preview": () => state.policy.bindings.map((b) => b.name + " → " + b.outbound),
      "hostLadder.control": () => {
        throw new Error("开发预览不更改宿主网络");
      },
    },
  };
}
