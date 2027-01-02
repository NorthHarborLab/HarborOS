import { encodeAppIntent } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import {
  countVisibleConnectionFormFields,
  createEmptyConnectionDraft,
  draftFromConnection,
  normalizeConnectionEnvColor,
  validateAndBuildConnectionPayload,
} from "../helpers/connectionForm";
import {
  mapPositionalRowsToFlatRecords,
  resolveOriginalColumnName,
  serializeRowsToCsv,
  serializeRowsToJson,
} from "../helpers/exportAndGrid";
import {
  extractFileNameFromPath,
  formatByteSize,
  parentDirectory,
  resolveOpenSqliteFileIntent,
  sqliteDialogHint,
} from "../helpers/intentAndPaths";
import { buildMonacoThemeData, formatMonacoHex, parseCssColorToRgba } from "../helpers/monacoTheme";
import { buildRedisKeyTree, formatRedisTtl } from "../helpers/redisTree";
import {
  buildSelectSqlTemplate,
  quoteSqlIdentifier,
  resolveExecutableSqlText,
} from "../helpers/sqlGenerator";
import {
  executeWithWriteConfirmation,
  isWriteConfirmationRequiredError,
  WRITE_CONFIRMATION_CODE,
} from "../helpers/writeConfirmation";

describe("文件意图与系统选择器提示", () => {
  it("从连接路径定位选择器目录，保留根目录和 Windows 盘符", () => {
    expect(parentDirectory("")).toBeUndefined();
    expect(parentDirectory("/data.db")).toBe("/");
    expect(parentDirectory("/data/db files/prod.sqlite")).toBe("/data/db files");
    expect(parentDirectory("C:\\demo.db")).toBe("C:\\");
    expect(parentDirectory("D:\\Data\\demo.db")).toBe("D:\\Data");
  });

  it("解析 open-sqlite-file 跨应用意图并拒绝无关或非法意图", () => {
    const encoded = encodeAppIntent({
      intent: "open-sqlite-file",
      filePath: "  /opt/mistyberry/data/identity.db  ",
    });
    expect(resolveOpenSqliteFileIntent(encoded)).toEqual({
      filePath: "/opt/mistyberry/data/identity.db",
    });

    const other = encodeAppIntent({
      intent: "reveal-path",
      path: "/srv/demo",
    });
    expect(resolveOpenSqliteFileIntent(other)).toBeNull();
    expect(resolveOpenSqliteFileIntent(null)).toBeNull();
    expect(resolveOpenSqliteFileIntent({ intent: "open-sqlite-file", filePath: "   " })).toBeNull();
  });

  it("路径仅用作选择器提示，忽略空值与控制字符", () => {
    for (const hostPath of [
      "/var/lib/sqlite/prod.db",
      "/etc/app/state.sqlite3",
      "/opt/mistyberry/configuration.db",
      "/home/hope/workspace/local.db",
      "/tmp/test-db.sqlite",
    ]) {
      const check = sqliteDialogHint(hostPath);
      expect(check.ok).toBe(true);
      expect(check.filePath).toBe(hostPath);
    }

    expect(sqliteDialogHint("   ").ok).toBe(false);
    expect(sqliteDialogHint("/tmp/bad\npath.db").ok).toBe(false);
    expect(sqliteDialogHint("/tmp/bad\0path.db").ok).toBe(false);
    expect(extractFileNameFromPath("/opt/mistyberry/identity.db")).toBe("identity.db");
    expect(formatByteSize(2048)).toBe("2.0 KiB");
  });
});

describe("db-studio 428 写入/DDL 二次确认闭环", () => {
  it("准确识别 status === 428 与 code === db_write_confirmation_required 错误", () => {
    expect(isWriteConfirmationRequiredError({ status: 428, message: "需要确认" })).toBe(true);
    expect(
      isWriteConfirmationRequiredError({
        status: 400,
        code: WRITE_CONFIRMATION_CODE,
        message: "需要确认",
      }),
    ).toBe(true);
    expect(
      isWriteConfirmationRequiredError({
        cause: { statusCode: 428 },
      }),
    ).toBe(true);
    expect(isWriteConfirmationRequiredError({ status: 403, code: "db_connection_readonly" })).toBe(
      false,
    );
    expect(isWriteConfirmationRequiredError(new Error("普通网络异常"))).toBe(false);
  });

  it("捕获 428 后向用户请求二次确认并在确认后携带 confirmWrite=true 重试", async () => {
    const attempt = vi.fn(async (confirmWrite?: boolean) => {
      if (!confirmWrite) {
        throw Object.assign(new Error("检测到 WRITE 语句，请确认"), {
          status: 428,
          code: WRITE_CONFIRMATION_CODE,
        });
      }
      return { totalAffectedRows: 3 };
    });
    const requestConfirmation = vi.fn(async () => true);

    const outcome = await executeWithWriteConfirmation({
      attempt,
      requestConfirmation,
    });

    expect(outcome).toEqual({ confirmed: true, value: { totalAffectedRows: 3 } });
    expect(attempt).toHaveBeenCalledTimes(2);
    expect(attempt).toHaveBeenNthCalledWith(1, undefined);
    expect(attempt).toHaveBeenNthCalledWith(2, true);
    expect(requestConfirmation).toHaveBeenCalledWith("检测到 WRITE 语句，请确认");
  });

  it("用户在 428 弹窗取消时不发起二次写入请求", async () => {
    const attempt = vi.fn(async () => {
      throw Object.assign(new Error("需要二次确认"), { status: 428 });
    });
    const outcome = await executeWithWriteConfirmation({
      attempt,
      requestConfirmation: async () => false,
    });
    expect(outcome).toEqual({ confirmed: false });
    expect(attempt).toHaveBeenCalledTimes(1);
  });
});

describe("db-studio CSV / JSON 导出序列化与表格位置行映射", () => {
  const columns = [
    { name: "id", dataType: "bigint" },
    { name: "note,text", dataType: "text" },
    { name: "nullable_col", dataType: "text" },
  ];
  const rows = [
    ["1900000000000000001", 'hello, "world"\nline2', null],
    [42, "plain", true],
  ];

  it("按 RFC 4180 规范转义逗号、双引号、换行与 NULL 并输出 UTF-8 BOM CSV", () => {
    const csv = serializeRowsToCsv(columns, rows, true);
    expect(csv.startsWith("\uFEFF")).toBe(true);
    const lines = csv.slice(1).split("\r\n");
    expect(lines[0]).toBe('id,"note,text",nullable_col');
    expect(lines[1]).toBe('1900000000000000001,"hello, ""world""\nline2",');
    expect(lines[2]).toBe("42,plain,true");
  });

  it("将位置数组结果集序列化为保留大整数字符串与同名列消歧的 JSON", () => {
    const dupCols = [
      { name: "id", dataType: "int8" },
      { name: "id", dataType: "int8" },
    ];
    const parsed = JSON.parse(serializeRowsToJson(dupCols, [["9007199254740993", 7]])) as Record<
      string,
      unknown
    >[];
    expect(parsed).toEqual([
      {
        id: "9007199254740993",
        id_2: 7,
      },
    ]);
  });

  it("安全映射带点号或括号的列名到扁平 Vxe 行键并支持反向解析服务端排序列", () => {
    const specialCols = [
      { name: "u.id", dataType: "int4" },
      { name: "count(*)", dataType: "int8" },
    ];
    const flat = mapPositionalRowsToFlatRecords(specialCols, [[10, 99]], "p1");
    expect(flat).toEqual([
      {
        __rowKey: "p1_0",
        c_0: 10,
        c_1: 99,
      },
    ]);
    expect(resolveOriginalColumnName("c_0", specialCols)).toBe("u.id");
    expect(resolveOriginalColumnName("c_1", specialCols)).toBe("count(*)");
    expect(resolveOriginalColumnName("c_9", specialCols)).toBeNull();
  });
});

describe("db-studio Redis : 命名空间键树聚合与 TTL 格式化", () => {
  it("将 : 分隔键聚合为多级命名空间目录树并精确统计各级子键数", () => {
    const tree = buildRedisKeyTree([
      { key: "mistyberry:session:101", keyType: "hash", ttlSeconds: 600 },
      { key: "mistyberry:session:102", keyType: "hash", ttlSeconds: 120 },
      { key: "mistyberry:config:theme", keyType: "string", ttlSeconds: null },
      { key: "standalone_key", keyType: "string", ttlSeconds: 45 },
      { key: ":leading_colon", keyType: "set", ttlSeconds: null },
    ]);

    expect(tree).toHaveLength(3);
    const mistyberryFolder = tree[0]!;
    expect(mistyberryFolder.kind).toBe("folder");
    if (mistyberryFolder.kind === "folder") {
      expect(mistyberryFolder.name).toBe("mistyberry");
      expect(mistyberryFolder.keyCount).toBe(3);
      expect(mistyberryFolder.children).toHaveLength(2);
      const configFolder = mistyberryFolder.children[0]!;
      const sessionFolder = mistyberryFolder.children[1]!;
      expect(configFolder.kind === "folder" && configFolder.keyCount).toBe(1);
      expect(sessionFolder.kind === "folder" && sessionFolder.keyCount).toBe(2);
    }

    const leadingLeaf = tree[1]!;
    expect(leadingLeaf.kind === "key" && leadingLeaf.item.key).toBe(":leading_colon");
    expect(formatRedisTtl(null)).toBe("永不过期");
    expect(formatRedisTtl(45)).toBe("45s");
    expect(formatRedisTtl(125)).toBe("2m 5s");
  });
});

describe("db-studio 方言 SQL 生成、选中执行、连接表单两列判定与动态主题", () => {
  it("按 PostgreSQL/SQLite 双引号与 MySQL 反引号方言生成安全 SELECT 语句", () => {
    expect(quoteSqlIdentifier('user"name', "postgres")).toBe('"user""name"');
    expect(quoteSqlIdentifier("order`id", "mysql")).toBe("`order``id`");

    const pgSql = buildSelectSqlTemplate({
      engine: "postgres",
      schema: "public",
      table: "users",
      columnNames: ["id", "email"],
      limit: 50,
    });
    expect(pgSql).toContain('("id"'.slice(1));
    expect(pgSql).toContain('"public"."users"');
    expect(pgSql).toContain("LIMIT 50;");

    const sqliteSql = buildSelectSqlTemplate({
      engine: "sqlite",
      schema: "main",
      table: "audit_logs",
    });
    expect(sqliteSql).toBe('SELECT * FROM "audit_logs" LIMIT 100;');
  });

  it("Ctrl+Enter 优先执行非空选中 SQL，无选中时回退为全文", () => {
    expect(resolveExecutableSqlText("SELECT 1;\nSELECT 2;", "  SELECT 2; ")).toEqual({
      sql: "SELECT 2;",
      fromSelection: true,
    });
    expect(resolveExecutableSqlText("  SELECT 1;  ", "   ")).toEqual({
      sql: "SELECT 1;",
      fromSelection: false,
    });
  });

  it("连接档案表单按引擎统计可见项（超 6 项触发两列）并校验分组与环境警示色", () => {
    expect(countVisibleConnectionFormFields("sqlite")).toBe(6);
    expect(countVisibleConnectionFormFields("postgres")).toBe(11);
    expect(countVisibleConnectionFormFields("mysql")).toBe(11);
    expect(countVisibleConnectionFormFields("redis")).toBe(11);

    const pgDraft = {
      ...createEmptyConnectionDraft("postgres"),
      name: "本地 PG",
      groupName: "  核心生产组  ",
      envColor: "prod" as const,
      host: "127.0.0.1",
      port: "5432",
      database: "mistyberry",
      username: "postgres",
      passwordSecretReference: "db/pg-main",
      readOnly: true,
    };
    const res = validateAndBuildConnectionPayload(pgDraft);
    expect(res.ok).toBe(true);
    if (res.ok) {
      expect(res.payload.passwordSecretReference).toBe("db/pg-main");
      expect(res.payload.port).toBe(5432);
      expect(res.payload.groupName).toBe("核心生产组");
      expect(res.payload.envColor).toBe("prod");
    }

    expect(
      validateAndBuildConnectionPayload({
        ...pgDraft,
        groupName: "x".repeat(65),
      }).ok,
    ).toBe(false);

    expect(normalizeConnectionEnvColor("STAGING")).toBe("staging");
    expect(normalizeConnectionEnvColor("unknown")).toBe("none");

    const restored = draftFromConnection({
      id: "c1",
      name: "线上主库",
      engine: "mysql",
      host: "10.0.0.5",
      port: 3306,
      database: "orders",
      username: "admin",
      passwordSecretReference: "sec/orders",
      sqliteFilePath: null,
      redisDatabase: null,
      sslMode: "require",
      readOnly: false,
      version: 2,
      createdAt: "2026-12-29T00:00:00Z",
      updatedAt: "2026-12-29T00:00:00Z",
      groupName: "电商集群",
      envColor: "prod",
    });
    expect(restored.groupName).toBe("电商集群");
    expect(restored.envColor).toBe("prod");
  });

  it("动态解析 CSS 颜色并构建无硬编码色值的 Monaco 明暗双模主题", () => {
    expect(parseCssColorToRgba("rgb(39 39 39 / 80%)")).toEqual({
      r: 39,
      g: 39,
      b: 39,
      a: 0.8,
    });
    const hex = formatMonacoHex({ r: 0, g: 103, b: 192, a: 1 }, false);
    expect(hex.length).toBe(7);

    const themeData = buildMonacoThemeData({
      mode: "dark",
      surface: { r: 39, g: 39, b: 39, a: 1 },
      surfaceMuted: { r: 28, g: 28, b: 28, a: 1 },
      surfaceElevated: { r: 44, g: 44, b: 44, a: 1 },
      text: { r: 230, g: 230, b: 230, a: 1 },
      textStrong: { r: 255, g: 255, b: 255, a: 1 },
      textMuted: { r: 197, g: 197, b: 197, a: 1 },
      textSubtle: { r: 141, g: 141, b: 141, a: 1 },
      border: { r: 255, g: 255, b: 255, a: 0.08 },
      borderStrong: { r: 255, g: 255, b: 255, a: 0.14 },
      accent: { r: 96, g: 205, b: 255, a: 1 },
    });
    expect(themeData.base).toBe("vs-dark");
    expect(themeData.colors["editor.background"]).toBeDefined();
  });
});
