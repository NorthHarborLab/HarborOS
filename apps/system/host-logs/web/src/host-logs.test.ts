import { describe, expect, it } from "vitest";
import type { DesktopHostLogItem, DesktopHostToolchain } from "@mistyberry/desktop-sdk";
import { defaultFilters } from "./host-logs/definitions/constants";
import { buildQuery, intentFilters, logText, priorityTone, timestamp } from "./host-logs/journal";
import { registrySummary, toolGroups } from "./host-logs/tools";

describe("日志查询与桌面 Intent", () => {
  it("默认查询近一小时且省略空参数", () => {
    expect(buildQuery({ ...defaultFilters, search: "   " })).toEqual({
      priority: "all",
      sinceMinutes: 60,
      limit: 200,
    });
  });

  it("转发服务、级别、七天范围及正则特殊字符", () => {
    const filters = {
      unit: "worker@1.service",
      search: "(warn|err)\\d+",
      sinceMinutes: 10080,
      priority: "warning",
    } as const;
    expect(buildQuery(filters)).toEqual({ ...filters, limit: 200 });
  });

  it("接收冷启动和已打开窗口的服务、搜索参数", () => {
    expect(
      intentFilters({ intent: "open-service-logs", unitName: "demo.service", search: "timeout" }),
    ).toEqual({ ...defaultFilters, unit: "demo.service", search: "timeout" });
  });

  it("仅指定搜索条件时不继承之前的单元和日志级别", () => {
    expect(intentFilters({ intent: "open-service-logs", search: "out of memory" })).toEqual({
      ...defaultFilters,
      search: "out of memory",
    });
  });

  it("不响应其他目标的 Intent", () => {
    expect(intentFilters({ intent: "focus-port", port: "80" })).toBeUndefined();
  });

  it("拒绝带换行的服务名称", () => {
    expect(
      intentFilters({ intent: "open-service-logs", unitName: "test\n.service" }),
    ).toBeUndefined();
  });
});

describe("Journald 行与导出", () => {
  const item: DesktopHostLogItem = {
    cursor: "s=a",
    timestamp: "2026-12-20T06:00:00.000Z",
    unit: "demo.service",
    priority: "err",
    pid: 23,
    identifier: "worker",
    message: "失败\n调用栈",
  };
  it("完整导出多行消息、原始时间和进程信息", () => {
    expect(logText([item])).toBe(
      "2026-12-20T06:00:00.000Z [err] demo.service worker[23] : 失败\n调用栈",
    );
  });
  it("无 PID 时保留原始日志内容", () => {
    expect(logText([{ ...item, pid: null }])).toContain("worker : 失败\n调用栈");
  });
  it("异常时间不影响其他行渲染", () => {
    expect(timestamp("unknown")).toBe("unknown");
  });
  it("覆盖严重错误、警告、信息与中性级别", () => {
    expect(["crit", "ERR", "warning", "info", "debug"].map(priorityTone)).toEqual([
      "danger",
      "danger",
      "warning",
      "info",
      "neutral",
    ]);
  });
});

describe("开发工具链快照", () => {
  const tool: DesktopHostToolchain = {
    id: "node",
    name: "Node.js",
    category: "runtime",
    installed: true,
    version: "24",
    executablePath: "/bin/node",
    hint: null,
  };
  it("同类工具保留安装和缺失项，未识别分类也不丢失", () => {
    const missing = {
      ...tool,
      id: "go",
      name: "Go",
      installed: false,
      version: null,
      executablePath: null,
    };
    const cli = { ...tool, id: "agy", name: "agy", category: "自定义" };
    expect(toolGroups([tool, cli, missing])).toEqual([
      ["开发运行时", [tool, missing]],
      ["自定义", [cli]],
    ]);
  });
  it("包源表与提示不显示 URL 用户信息、查询和片段", () => {
    expect(
      registrySummary({
        ecosystem: "npm",
        source: "https://user@example.org/registry?x=demo#part",
        configPath: "~/.npmrc",
      }).source,
    ).toBe("https://example.org/registry");
  });
  it("保留本地包源路径", () => {
    expect(
      registrySummary({ ecosystem: "NuGet", source: "/opt/nuget", configPath: "NuGet.Config" })
        .source,
    ).toBe("/opt/nuget");
  });
});

describe("SDK 1.2.0 布局与宿主级反馈合规自检", () => {
  it("接入 AppSidebarLayout 与 useAppFeedback，零页内 FeedbackToast / .banner / window.alert / 硬编码颜色", async () => {
    const fs = await import("node:fs");
    const path = await import("node:path");
    const srcRoot = path.resolve(import.meta.dirname);
    const files: string[] = [];
    const walk = (dir: string) => {
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) walk(full);
        else if (/\.(vue|ts|css)$/.test(entry.name) && !entry.name.endsWith(".test.ts")) {
          files.push(full);
        }
      }
    };
    walk(srcRoot);

    const appSource = fs.readFileSync(path.join(srcRoot, "host-logs/HostLogsApp.vue"), "utf8");
    expect(appSource).toContain("AppSidebarLayout");
    expect(appSource).toContain("useMistyBerryDesktop");

    for (const filePath of files) {
      const content = fs.readFileSync(filePath, "utf8");
      expect(content, filePath).not.toMatch(/FeedbackToast|useToastFeedback/);
      expect(content, filePath).not.toMatch(/window\.(alert|confirm)\b/);
      expect(content, filePath).not.toMatch(/crypto\.randomUUID|navigator\.clipboard/);
      if (filePath.endsWith(".vue") || filePath.endsWith(".css")) {
        expect(content, filePath).not.toMatch(/<h1[\s>]/i);
        expect(content, filePath).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
      }
    }
  });
});
