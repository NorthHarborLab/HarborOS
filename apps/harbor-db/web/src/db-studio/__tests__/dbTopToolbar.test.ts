import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import { parse as parseSfc } from "vue/compiler-sfc";
import { describe, expect, it } from "vitest";
import DbTopToolbar from "../components/DbTopToolbar.vue";
import type { ActiveDbTarget, AdhocSqliteEntry, DesktopDbConnection } from "../definitions/types";
import { locale, t } from "../locale";

const studioDir = resolve(fileURLToPath(new URL("..", import.meta.url)));

const sampleConnections: DesktopDbConnection[] = [
  {
    id: "c-dev",
    name: "yika",
    engine: "postgres",
    host: "127.0.0.1",
    port: 5432,
    database: "postgres",
    username: "postgres",
    passwordSecretReference: "personal:yika-pg",
    sqliteFilePath: null,
    redisDatabase: null,
    sslMode: "prefer",
    readOnly: false,
    version: 1,
    createdAt: "2026-12-29T00:00:00Z",
    updatedAt: "2026-12-29T00:00:00Z",
    envColor: "dev",
  },
  {
    id: "c-prod",
    name: "核心账务库",
    engine: "mysql",
    host: "10.0.0.12",
    port: 3306,
    database: "ledger",
    username: "audit_ro",
    passwordSecretReference: "db-prod-ro",
    sqliteFilePath: null,
    redisDatabase: null,
    sslMode: "require",
    readOnly: true,
    version: 2,
    createdAt: "2026-12-29T00:00:00Z",
    updatedAt: "2026-12-29T00:00:00Z",
    envColor: "prod",
  },
];

const sampleAdhoc: AdhocSqliteEntry[] = [
  {
    key: "sqlite:1",
    filePath: "grant-token-sqlite-1",
    fileName: "local-cache.sqlite",
    sizeBytes: 4096,
    writableByProcess: false,
    existingConnectionId: null,
    initialTables: [],
  },
];

describe("MistyBerry DB 2.1.1 顶部上下文工具栏 Fluent 视觉与连接快速切换器", () => {
  it("db-studio.css 彻底清除整栏环境染色与顶部刺眼色线，100% 使用双模 CSS Token", () => {
    const css = readFileSync(resolve(studioDir, "db-studio.css"), "utf8");

    expect(css).not.toMatch(/\.db-toolbar\[data-env=/);
    expect(css).not.toMatch(/inset\s+0\s+2px\s+0/);

    const toolbarBlock = css.match(/\.db-toolbar\s*\{[^}]+\}/)?.[0] ?? "";
    expect(toolbarBlock).toContain("height: 40px;");
    expect(toolbarBlock).toContain("background: var(--surface-muted);");
    expect(toolbarBlock).toContain("border-bottom: 1px solid var(--border);");
    expect(toolbarBlock).toContain("overflow: visible;");

    expect(css.match(/#[0-9a-fA-F]{3,8}\b/g)).toBeNull();
    expect(css.match(/\brgba?\s*\(/g)).toBeNull();
  });

  it("DbTopToolbar.vue 图标尺寸 100% 为偶数，且所有文案均接入 t() 并具备英文翻译", () => {
    const src = readFileSync(resolve(studioDir, "components/DbTopToolbar.vue"), "utf8");

    const oddSizes: string[] = [];
    for (const match of src.matchAll(/:size="(\d+)"/g)) {
      const px = Number(match[1]);
      if (px % 2 !== 0) {
        oddSizes.push(`:size="${px}"`);
      }
    }
    expect(oddSizes).toEqual([]);

    const { descriptor, errors } = parseSfc(src, { filename: "DbTopToolbar.vue" });
    expect(errors).toEqual([]);

    const checkedAttrs = new Set(["title", "alt", "label", "aria-label", "placeholder"]);
    const rawChineseHits: string[] = [];
    const walk = (node: unknown) => {
      if (!node || typeof node !== "object") return;
      const n = node as {
        type?: number;
        content?: string;
        props?: { type?: number; name?: string; value?: { content?: string } }[];
        children?: unknown[];
      };
      if (n.type === 2 && typeof n.content === "string" && /[\u4e00-\u9fff]/u.test(n.content)) {
        rawChineseHits.push(n.content.trim());
      }
      for (const prop of n.props ?? []) {
        if (
          prop.type === 6 &&
          prop.name &&
          checkedAttrs.has(prop.name) &&
          prop.value?.content &&
          /[\u4e00-\u9fff]/u.test(prop.value.content)
        ) {
          rawChineseHits.push(`${prop.name}=${prop.value.content}`);
        }
      }
      for (const child of n.children ?? []) {
        walk(child);
      }
    };
    walk(descriptor.template?.ast);
    expect(rawChineseHits).toEqual([]);

    const prevLocale = locale.value;
    try {
      locale.value = "en-US";
      const untranslated: string[] = [];
      for (const match of src.matchAll(/\bt\(\s*(["'])((?:\\.|(?!\1).)*)\1\s*\)/g)) {
        const key = match[2]!.replace(/\\(["'])/g, "$1");
        if (/[\u4e00-\u9fff]/u.test(key) && t(key) === key) {
          untranslated.push(key);
        }
      }
      expect(untranslated).toEqual([]);
    } finally {
      locale.value = prevLocale;
    }
  });

  it("初始零连接空状态仅给新建连接赋予 .primary 引导，连接就绪后彻底取消常驻 .primary 并收敛胶囊与纯图标刷新", async () => {
    const emptyHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(DbTopToolbar, {
            activeTarget: null,
            connections: [],
            adhocFiles: [],
            canQuery: true,
            canWrite: true,
            canManage: true,
            refreshBusy: false,
            redisTabMode: "keys",
          }),
      }),
    );

    expect(emptyHtml).toMatch(/class="[^"]*\bprimary\b[^"]*"[^>]*data-testid="btn-new-connection"/);
    expect(emptyHtml).toContain("未选择目标连接");

    const devTarget: ActiveDbTarget = {
      kind: "connection",
      key: "conn:c-dev",
      connectionId: "c-dev",
      name: "yika",
      engine: "postgres",
      readOnly: false,
      connection: sampleConnections[0]!,
    };

    const devHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(DbTopToolbar, {
            activeTarget: devTarget,
            connections: sampleConnections,
            adhocFiles: sampleAdhoc,
            activeDatabase: "postgres",
            activeSchema: "public",
            canQuery: true,
            canWrite: true,
            canManage: true,
            refreshBusy: false,
            redisTabMode: "keys",
          }),
      }),
    );

    // 已有连接时顶栏不存在任何 .primary 高亮按钮或 .db-pill 糖果大胶囊
    expect(devHtml).not.toMatch(/\bprimary\b/);
    expect(devHtml).not.toContain("db-pill");
    expect(devHtml).not.toContain('data-env="dev" aria-label=');
    // 连接快速切换器展示环境圆点、连接名与静音短标 PG，右侧跟 / postgres / public 面包屑
    expect(devHtml).toContain('data-testid="conn-switcher-trigger"');
    expect(devHtml).toContain('class="db-conn-env-dot" data-env="dev"');
    expect(devHtml).toContain(">yika<");
    expect(devHtml).toContain(">PG<");
    expect(devHtml).toContain('data-testid="active-target-breadcrumbs"');
    expect(devHtml).toContain(">/<");
    expect(devHtml).toContain(">postgres<");
    expect(devHtml).toContain(">public<");
    // 可写开发库不挂绿色“受控读写”或环境标签
    expect(devHtml).not.toContain("受控读写");
    expect(devHtml).not.toContain('data-testid="active-readonly-badge"');
    expect(devHtml).not.toContain('data-testid="active-env-badge"');
    // 最右侧刷新按钮为纯图标按钮，无可见“刷新”文字节点，保留 title 与 aria-label
    expect(devHtml).toMatch(
      /class="db-top-icon-btn"[^>]*title="刷新"[^>]*aria-label="刷新"[^>]*data-testid="btn-refresh-all"/,
    );
    expect(devHtml).not.toContain(">刷新<");
  });

  it("只读生产连接渲染低调细框“只读”与“生产”微标签，连接快速切换下拉面板支持列出已保存连接与临时 SQLite 文件", async () => {
    const prodTarget: ActiveDbTarget = {
      kind: "connection",
      key: "conn:c-prod",
      connectionId: "c-prod",
      name: "核心账务库",
      engine: "mysql",
      readOnly: true,
      connection: sampleConnections[1]!,
    };

    const openHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(DbTopToolbar, {
            activeTarget: prodTarget,
            connections: sampleConnections,
            adhocFiles: sampleAdhoc,
            activeDatabase: "ledger",
            canQuery: true,
            canWrite: true,
            canManage: true,
            refreshBusy: false,
            redisTabMode: "keys",
            initialSwitcherOpen: true,
          }),
      }),
    );

    expect(openHtml).not.toMatch(/\bprimary\b/);
    expect(openHtml).toContain('data-testid="active-readonly-badge"');
    expect(openHtml).toContain(">只读<");
    expect(openHtml).toContain('data-testid="active-env-badge"');
    expect(openHtml).toContain(">生产<");
    expect(openHtml).not.toContain(">生产环境<");
    expect(openHtml).not.toContain(">只读保护<");

    // 展开的快速切换菜单同时包含已保存连接与临时 SQLite 文件
    expect(openHtml).toContain('data-testid="conn-switcher-menu"');
    expect(openHtml).toContain('data-testid="conn-option-c-dev"');
    expect(openHtml).toContain('data-testid="conn-option-c-prod"');
    expect(openHtml).toContain('data-testid="adhoc-option-sqlite:1"');
    expect(openHtml).toContain("local-cache.sqlite");
    expect(openHtml).toContain(">MySQL<");
    expect(openHtml).toContain(">SQLite<");
  });
});
