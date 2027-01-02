import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import { describe, expect, it, vi } from "vitest";
import { createDbStudioApi, type MistyBerryDesktopClient } from "../api";
import DbActivityRail from "../components/DbActivityRail.vue";
import DbOpenTabsSidebarPane from "../components/DbOpenTabsSidebarPane.vue";
import DbToolsSidebarPane from "../components/DbToolsSidebarPane.vue";
import DbTopToolbar from "../components/DbTopToolbar.vue";
import { ACTIVITY_RAIL_WIDTH } from "../definitions/constants";
import type { ActiveDbTarget, RelationalWorkspaceTab } from "../definitions/types";
import {
  createEmptyConnectionDraft,
  draftFromConnection,
  isAutoManagedDbSecretKey,
  validateAndBuildConnectionPayload,
} from "../helpers/connectionForm";
import { locale, t } from "../locale";
import { createSchemaApi } from "../features/schema/schemaApi";
import {
  buildExportFileName,
  cloneTableDesignAst,
  computeErDiagramLayout,
  createEmptyColumnDraft,
  createEmptyTableDesignDraft,
  createSchemaDraftId,
  decodeBase64ToUint8Array,
  detectClientSqliteRebuildNeeded,
  envColorMeta,
  getEngineCapabilities,
  getEngineCategoryKeys,
  getEngineDataTypeCatalog,
  getPrivilegeCatalog,
  getTableDesignerTabs,
  getTableSubfeatureKinds,
  groupConnectionsByFolder,
  moveDraftItem,
  normalizeEnvColor,
  toggleColumnPrimaryKey,
  validateTableDesignDraft,
} from "../features/schema/schemaHelpers";
import { SCHEMA_EN_MESSAGES, st } from "../features/schema/schemaLocale";
import type { ErDiagramData, SchemaConnectionProfile } from "../features/schema/schemaTypes";

describe("引擎特性矩阵、Navicat 分类层级与表子特性过滤", () => {
  it("按 PostgreSQL / MySQL / SQLite / Redis 精确返回能力开关与分类目录", () => {
    const pgCap = getEngineCapabilities("postgres");
    expect(pgCap.schemas).toBe(true);
    expect(pgCap.materializedViews).toBe(true);
    expect(pgCap.excludes).toBe(true);
    expect(pgCap.rules).toBe(true);
    expect(pgCap.physicalColumnReorder).toBe(false);

    const mysqlCap = getEngineCapabilities("mysql");
    expect(mysqlCap.schemas).toBe(false);
    expect(mysqlCap.events).toBe(true);
    expect(mysqlCap.physicalColumnReorder).toBe(true);
    expect(mysqlCap.charsets).toBe(true);

    const sqliteCap = getEngineCapabilities("sqlite");
    expect(sqliteCap.tableRebuild).toBe(true);
    expect(sqliteCap.sessionsMonitor).toBe(false);

    expect(getEngineCapabilities("redis").databases).toBe(false);

    expect(getEngineCategoryKeys("postgres")).toEqual([
      "tables",
      "views",
      "materializedViews",
      "routines",
      "queries",
      "sequences",
      "types",
      "users",
    ]);
    expect(getEngineCategoryKeys("mysql")).toEqual([
      "tables",
      "views",
      "routines",
      "events",
      "queries",
      "users",
    ]);
    expect(getEngineCategoryKeys("sqlite")).toEqual([
      "tables",
      "views",
      "indexes",
      "triggers",
      "queries",
    ]);
  });

  it("按数据库方言过滤表下钻子特性节点与表设计器子标签栏", () => {
    expect(getTableSubfeatureKinds("postgres", false)).toEqual([
      "columns",
      "indexes",
      "foreignKeys",
      "uniqueKeys",
      "checks",
      "excludes",
      "rules",
      "triggers",
    ]);
    expect(getTableSubfeatureKinds("postgres", true)).toContain("partitions");

    const mysqlSubs = getTableSubfeatureKinds("mysql", true);
    expect(mysqlSubs).not.toContain("excludes");
    expect(mysqlSubs).not.toContain("rules");
    expect(mysqlSubs).toContain("partitions");

    const sqliteSubs = getTableSubfeatureKinds("sqlite", true);
    expect(sqliteSubs).toEqual([
      "columns",
      "indexes",
      "foreignKeys",
      "uniqueKeys",
      "checks",
      "triggers",
    ]);

    expect(getTableDesignerTabs("postgres")).toContain("excludes");
    expect(getTableDesignerTabs("postgres")).toContain("rules");
    expect(getTableDesignerTabs("mysql")).not.toContain("excludes");
    expect(getTableDesignerTabs("sqlite")).not.toContain("partitions");
  });

  it("提供按引擎分类的数据类型目录与多级权限目录", () => {
    expect(getEngineDataTypeCatalog("postgres").flatMap((g) => g.types)).toContain("jsonb");
    expect(getEngineDataTypeCatalog("mysql").flatMap((g) => g.types)).toContain("longtext");
    expect(getEngineDataTypeCatalog("sqlite").flatMap((g) => g.types)).toContain("INTEGER");

    expect(getPrivilegeCatalog("postgres", "schema")).toEqual(["USAGE", "CREATE"]);
    expect(getPrivilegeCatalog("mysql", "global")).toContain("SHOW DATABASES");
  });
});

describe("表设计器草稿校验、联合主键重排与 SQLite 表重建检测", () => {
  it("校验空表名、无字段、空字段名与大小写不敏感的重复字段名", () => {
    const draft = createEmptyTableDesignDraft("postgres", "public", "app");
    expect(validateTableDesignDraft(draft)).toEqual({ ok: true });

    draft.tableName = "   ";
    expect(validateTableDesignDraft(draft).ok).toBe(false);

    draft.tableName = "orders";
    const col2 = createEmptyColumnDraft("postgres", 2);
    col2.name = "ID";
    draft.columns.push(col2);
    const dupCheck = validateTableDesignDraft(draft);
    expect(dupCheck.ok).toBe(false);

    col2.name = "   ";
    expect(validateTableDesignDraft(draft).ok).toBe(false);

    draft.columns = [];
    expect(validateTableDesignDraft(draft).ok).toBe(false);
  });

  it("支持联合主键一键切换、自动设置非空与紧凑重编号 (1, 2 -> 移除 1 -> 1)", () => {
    const c1 = createEmptyColumnDraft("postgres", 1, true);
    const c2 = createEmptyColumnDraft("postgres", 2, false);
    const c3 = createEmptyColumnDraft("postgres", 3, false);

    let cols = [c1, c2, c3];
    expect(cols[0]?.primaryKeyOrder).toBe(1);
    expect(cols[1]?.primaryKeyOrder).toBeNull();

    cols = toggleColumnPrimaryKey(cols, c3.id);
    expect(cols[0]?.primaryKeyOrder).toBe(1);
    expect(cols[2]?.primaryKeyOrder).toBe(2);
    expect(cols[2]?.notNull).toBe(true);

    // 移除第一个主键后，c3 序号自动紧凑变为 1
    cols = toggleColumnPrimaryKey(cols, c1.id);
    expect(cols[0]?.primaryKeyOrder).toBeNull();
    expect(cols[2]?.primaryKeyOrder).toBe(1);

    const moved = moveDraftItem(cols, 2, -1);
    expect(moved[1]?.id).toBe(c3.id);
  });

  it("准确检测 SQLite 需要事务性重建表的结构变更而普通末尾加列无需重建", () => {
    const original = createEmptyTableDesignDraft("sqlite", "main", "main");
    original.tableName = "audit_events";
    original.originalTableName = "audit_events";
    original.columns[0]!.originalName = "id";

    const addTailColDraft = cloneTableDesignAst(original);
    const added = createEmptyColumnDraft("sqlite", 2, false);
    added.name = "payload";
    added.originalName = null;
    addTailColDraft.columns.push(added);
    expect(detectClientSqliteRebuildNeeded(original, addTailColDraft)).toBe(false);

    const alterTypeDraft = cloneTableDesignAst(original);
    alterTypeDraft.columns[0]!.dataType = "TEXT";
    expect(detectClientSqliteRebuildNeeded(original, alterTypeDraft)).toBe(true);

    const strictOptDraft = cloneTableDesignAst(original);
    strictOptDraft.options.strict = true;
    expect(detectClientSqliteRebuildNeeded(original, strictOptDraft)).toBe(true);
  });
});

describe("零依赖逆向 ER 图分层与网格布局坐标计算", () => {
  it("按外键引用拓扑将父表置于左侧层、子表置于右侧层并支持自引用闭环曲线", () => {
    const erData: ErDiagramData = {
      schema: "public",
      tables: [
        {
          schema: "public",
          name: "orders",
          columns: [
            {
              name: "id",
              dataType: "bigint",
              isPrimaryKey: true,
              isForeignKey: false,
              nullable: false,
            },
            {
              name: "user_id",
              dataType: "bigint",
              isPrimaryKey: false,
              isForeignKey: true,
              nullable: false,
            },
          ],
        },
        {
          schema: "public",
          name: "users",
          columns: [
            {
              name: "id",
              dataType: "bigint",
              isPrimaryKey: true,
              isForeignKey: false,
              nullable: false,
            },
            {
              name: "manager_id",
              dataType: "bigint",
              isPrimaryKey: false,
              isForeignKey: true,
              nullable: true,
            },
          ],
        },
        {
          schema: "public",
          name: "settings",
          columns: [
            {
              name: "key",
              dataType: "varchar",
              isPrimaryKey: true,
              isForeignKey: false,
              nullable: false,
            },
          ],
        },
      ],
      relations: [
        {
          id: "fk_orders_user",
          constraintName: "fk_orders_user",
          sourceSchema: "public",
          sourceTable: "orders",
          sourceColumns: ["user_id"],
          targetSchema: "public",
          targetTable: "users",
          targetColumns: ["id"],
        },
        {
          id: "fk_users_manager",
          constraintName: "fk_users_manager",
          sourceSchema: "public",
          sourceTable: "users",
          sourceColumns: ["manager_id"],
          targetSchema: "public",
          targetTable: "users",
          targetColumns: ["id"],
        },
      ],
    };

    const layout = computeErDiagramLayout(erData);
    expect(layout.nodes).toHaveLength(3);
    expect(layout.edges).toHaveLength(2);
    expect(layout.width).toBeGreaterThan(500);
    expect(layout.height).toBeGreaterThan(150);

    const usersNode = layout.nodes.find((n) => n.table.name === "users")!;
    const ordersNode = layout.nodes.find((n) => n.table.name === "orders")!;
    expect(usersNode.x).toBeLessThan(ordersNode.x);
    expect(usersNode.columnAnchorY.id).toBeGreaterThan(usersNode.y);

    const selfLoop = layout.edges.find((e) => e.id === "fk_users_manager")!;
    expect(selfLoop.isSelfLoop).toBe(true);
    expect(selfLoop.pathD).toContain("C ");
  });

  it("空库返回安全的默认画布尺寸", () => {
    const empty = computeErDiagramLayout({ tables: [], relations: [] });
    expect(empty.nodes).toEqual([]);
    expect(empty.edges).toEqual([]);
    expect(empty.width).toBe(640);
  });
});

describe("流式导出文件名、Base64 二进制解码、连接分组与双语词条", () => {
  it("规范化 7 种导出格式扩展名并精确解码 Base64 二进制载荷", () => {
    expect(buildExportFileName("public.user orders!", "csv")).toBe("public.user_orders.csv");
    expect(buildExportFileName("report.md", "markdown")).toBe("report.md");
    expect(buildExportFileName("monthly_sheet", "xlsx")).toBe("monthly_sheet.xlsx");
    expect(buildExportFileName("dump", "sql")).toBe("dump.sql");
    expect(buildExportFileName("events", "ndjson")).toBe("events.ndjson");

    // "PK\x03\x04" (ZIP / XLSX magic header) -> Base64 "UEsDBA=="
    const bytes = decodeBase64ToUint8Array("UEsDBA==");
    expect(Array.from(bytes)).toEqual([0x50, 0x4b, 0x03, 0x04]);
    expect(decodeBase64ToUint8Array("").byteLength).toBe(0);
  });

  it("支持连接分组折叠聚合、环境警示色识别与非安全上下文兼容 ID 生成", () => {
    expect(createSchemaDraftId("col")).toMatch(/^col_[a-f0-9]{12}$/);
    expect(normalizeEnvColor("PRODUCTION")).toBe("prod");
    expect(normalizeEnvColor("staging")).toBe("staging");
    expect(normalizeEnvColor("dev")).toBe("dev");
    expect(normalizeEnvColor(null)).toBe("none");
    expect(envColorMeta("prod")?.tone).toBe("danger");
    expect(envColorMeta("none")).toBeNull();

    const conns = [
      { id: "1", name: "Core Prod", engine: "postgres", readOnly: true, groupName: "生产集群" },
      { id: "2", name: "Local Dev", engine: "sqlite", readOnly: false, groupName: null },
      { id: "3", name: "Replica", engine: "postgres", readOnly: true, groupName: "生产集群" },
    ] as unknown as SchemaConnectionProfile[];

    const groups = groupConnectionsByFolder(conns, "未分组");
    expect(groups).toHaveLength(2);
    expect(groups[0]?.groupName).toBe("生产集群");
    expect(groups[0]?.items).toHaveLength(2);
    expect(groups[1]?.isUngrouped).toBe(true);
  });

  it("在中英文 locale 切换时返回完整对应的 schemaLocale 翻译文案", () => {
    const prev = locale.value;
    try {
      locale.value = "zh-CN";
      expect(st("表设计器")).toBe("表设计器");
      locale.value = "en-US";
      expect(st("表设计器")).toBe("Table designer");
      expect(Object.keys(SCHEMA_EN_MESSAGES).length).toBeGreaterThan(200);
    } finally {
      locale.value = prev;
    }
  });
});

describe("schemaApi /v2 接口契约适配与 HTTP 428 透传", () => {
  it("对齐 backend-schema 与 backend-data 的 /v2 请求与响应格式并保留 428 状态码", async () => {
    const requestMock = vi.fn(async (req: { path: string; body?: unknown }) => {
      if (req.path === "/v2/catalog/hierarchy") {
        return {
          status: 200,
          bodyText: JSON.stringify({
            engine: "postgres",
            currentDatabase: "mistyberry",
            currentSchema: "public",
            databases: [{ name: "mistyberry", isCurrent: true, schemas: [{ name: "public" }] }],
          }),
        };
      }
      if (req.path === "/v2/io/import/preview") {
        return {
          status: 200,
          bodyText: JSON.stringify({
            detectedFormat: "csv",
            totalPreviewRows: 2,
            columns: [
              {
                sourceColumn: "id",
                suggestedTargetColumn: "id",
                inferredType: "bigint",
                nullable: false,
              },
              {
                sourceColumn: "email",
                suggestedTargetColumn: "email",
                inferredType: "varchar(255)",
                nullable: true,
              },
            ],
            sampleRows: [
              ["1", "alice@example.com"],
              ["2", "bob@example.com"],
            ],
          }),
        };
      }
      if (req.path === "/v2/data-sync/compare") {
        return {
          status: 200,
          bodyText: JSON.stringify({
            engine: "postgres",
            tables: [
              {
                sourceTable: "users",
                primaryKeys: ["id"],
                sameCount: 10,
                insertCount: 1,
                updateCount: 1,
                deleteCount: 0,
                samples: [
                  {
                    diffKind: "update",
                    key: "1",
                    sourceRow: { id: 1, name: "Alice V2" },
                    targetRow: { id: 1, name: "Alice V1" },
                    changedColumns: ["name"],
                  },
                ],
              },
            ],
          }),
        };
      }
      if (req.path === "/v2/designers/table/save") {
        return {
          status: 428,
          bodyText: JSON.stringify({
            code: "db_write_confirmation_required",
            message: "确认 DDL 变更",
          }),
        };
      }
      return { status: 200, bodyText: "{}" };
    });

    const fakeClient = {
      appBackend: { request: requestMock },
      clipboard: { writeText: vi.fn() },
      dialogs: { openFile: vi.fn() },
    } as unknown as MistyBerryDesktopClient;

    const api = createSchemaApi(fakeClient);

    const hierarchy = await api.fetchCatalogHierarchy({ connectionId: "c1" }, "postgres");
    expect(hierarchy.databases[0]?.name).toBe("mistyberry");
    expect(hierarchy.capabilities.excludes).toBe(true);

    const preview = await api.previewImport({ format: "csv", rawContent: "id,email\n1,a" });
    expect(preview.columns[0]?.sourceField).toBe("id");
    expect(preview.sampleRows[0]).toEqual({ id: "1", email: "alice@example.com" });

    const dataSync = await api.compareDataSync({
      source: { connectionId: "c1", database: "db1", schema: "public" },
      target: { connectionId: "c2", database: "db2", schema: "public" },
    });
    expect(dataSync.tables[0]?.tableName).toBe("users");
    expect(dataSync.tables[0]?.sampleDiffs[0]?.op).toBe("update");
    expect(
      dataSync.tables[0]?.sampleDiffs[0]?.cells.find((c) => c.column === "name")?.changed,
    ).toBe(true);

    await expect(
      api.saveTableDesign({
        connectionId: "c1",
        isNewTable: true,
        draft: createEmptyTableDesignDraft("postgres"),
      }),
    ).rejects.toMatchObject({
      status: 428,
      code: "db_write_confirmation_required",
    });
  });

  it("轻量级 /v2/catalog/autocomplete-columns 与 /v2/secrets 正确规范化列注释与个人/服务密钥", async () => {
    const requestMock = vi.fn(async (req: { path: string; method?: string }) => {
      if (req.path === "/v2/catalog/autocomplete-columns") {
        return {
          status: 200,
          bodyText: JSON.stringify({
            database: "mistyberry",
            schema: "public",
            columns: [
              {
                table: "Users",
                column: "ParentId",
                dataType: "bigint",
                comment: "上级用户主键",
                isPrimaryKey: false,
              },
              {
                table: "Users",
                column: "Id",
                dataType: "bigint",
                comment: "主键",
                isPrimaryKey: true,
              },
            ],
          }),
        };
      }
      if (req.path === "/v2/secrets") {
        return {
          status: 200,
          bodyText: JSON.stringify({
            items: [
              {
                secretKey: "personal:pg-prod-pwd",
                name: "个人 · 生产 PG 密码",
                category: "database",
                description: "",
                updatedAtMs: 1700000000000,
              },
              {
                secretKey: "svc-mysql-pwd",
                name: "订单库服务密钥",
                category: "database",
                description: "",
                updatedAtMs: 1700000000100,
              },
            ],
          }),
        };
      }
      return { status: 200, bodyText: "{}" };
    });

    const fakeClient = {
      appBackend: { request: requestMock },
      clipboard: { writeText: vi.fn() },
      dialogs: { openFile: vi.fn(), pickSecret: vi.fn() },
    } as unknown as MistyBerryDesktopClient;

    const schemaApi = createSchemaApi(fakeClient);
    const dbApi = createDbStudioApi(fakeClient);

    const ac = await schemaApi.fetchAutocompleteColumns({
      connectionId: "c1",
      database: "mistyberry",
      schema: "public",
    });
    expect(ac.database).toBe("mistyberry");
    expect(ac.schema).toBe("public");
    expect(ac.columns).toHaveLength(2);
    expect(ac.columns[0]).toEqual({
      table: "Users",
      column: "ParentId",
      dataType: "bigint",
      comment: "上级用户主键",
      isPrimaryKey: false,
    });
    expect(ac.columns[1]?.isPrimaryKey).toBe(true);

    const secrets = await dbApi.listSecrets();
    expect(secrets).toHaveLength(2);
    expect(secrets[0]?.scope).toBe("personal");
    expect(secrets[0]?.secretKey).toBe("personal:pg-prod-pwd");
    expect(secrets[1]?.scope).toBe("service");
    expect(secrets[1]?.secretKey).toBe("svc-mysql-pwd");
  });
});

describe("MistyBerry DB 2.1.0 双模式密码录入与 MistyBerry Code 分区工作台组件", () => {
  it("支持直接输入密码托管入库、编辑留空保持原绑定密钥、以及引用 personal: 个人密钥", () => {
    expect(ACTIVITY_RAIL_WIDTH).toBe(44);
    expect(isAutoManagedDbSecretKey("mistyberry-db-0123456789abcdef0123456789abcdef")).toBe(true);
    expect(isAutoManagedDbSecretKey("personal:my-pg")).toBe(false);

    // 1. 新建连接直接输入密码 -> payload 携带 password
    const directNew = {
      ...createEmptyConnectionDraft("postgres"),
      name: "直连密码库",
      host: "10.0.0.12",
      port: "5432",
      database: "app",
      username: "postgres",
      passwordMode: "direct" as const,
      password: "S3cret!Password",
    };
    const resDirect = validateAndBuildConnectionPayload(directNew);
    expect(resDirect.ok).toBe(true);
    if (resDirect.ok) {
      expect(resDirect.payload.password).toBe("S3cret!Password");
      expect(resDirect.payload.passwordSecretReference).toBeNull();
    }

    // 2. 编辑自动托管密钥的连接时，默认 direct 模式，留空保持原 passwordSecretReference 不变
    const autoManagedConn = draftFromConnection({
      id: "conn-1",
      name: "托管连接",
      engine: "postgres",
      host: "127.0.0.1",
      port: 5432,
      database: "mistyberry",
      username: "mistyberry",
      passwordSecretReference: "mistyberry-db-0123456789abcdef0123456789abcdef",
      sqliteFilePath: null,
      redisDatabase: null,
      sslMode: "prefer",
      readOnly: false,
      version: 1,
      createdAt: "2026-12-29T00:00:00Z",
      updatedAt: "2026-12-29T00:00:00Z",
    });
    expect(autoManagedConn.passwordMode).toBe("direct");
    expect(autoManagedConn.password).toBe("");
    const resKeep = validateAndBuildConnectionPayload(autoManagedConn);
    expect(resKeep.ok).toBe(true);
    if (resKeep.ok) {
      expect(resKeep.payload.password).toBeUndefined();
      expect(resKeep.payload.passwordSecretReference).toBe(
        "mistyberry-db-0123456789abcdef0123456789abcdef",
      );
    }

    // 3. 编辑引用个人密钥的连接时，自动识别为 secret 模式并保留 personal:xxx 引用
    const personalSecretConn = draftFromConnection({
      id: "conn-2",
      name: "个人密钥连接",
      engine: "mysql",
      host: "127.0.0.1",
      port: 3306,
      database: "orders",
      username: "root",
      passwordSecretReference: "personal:mysql-root",
      sqliteFilePath: null,
      redisDatabase: null,
      sslMode: "prefer",
      readOnly: true,
      version: 3,
      createdAt: "2026-12-29T00:00:00Z",
      updatedAt: "2026-12-29T00:00:00Z",
    });
    expect(personalSecretConn.passwordMode).toBe("secret");
    const resPersonal = validateAndBuildConnectionPayload({
      ...personalSecretConn,
      password: "ignored-in-secret-mode",
    });
    expect(resPersonal.ok).toBe(true);
    if (resPersonal.ok) {
      expect(resPersonal.payload.password).toBeUndefined();
      expect(resPersonal.payload.passwordSecretReference).toBe("personal:mysql-root");
    }

    // 4. 非法控制字符密钥引用拦截
    expect(
      validateAndBuildConnectionPayload({
        ...personalSecretConn,
        passwordSecretReference: "personal:bad\nkey",
      }).ok,
    ).toBe(false);
  });

  it("极简顶栏仅保留 4 项高频操作与面包屑，44px 活动栏与工具箱/已打开标签侧栏职责清晰", async () => {
    const pgTarget: ActiveDbTarget = {
      kind: "connection",
      key: "conn:c1",
      connectionId: "c1",
      name: "核心生产 PG",
      engine: "postgres",
      readOnly: true,
      connection: {
        id: "c1",
        name: "核心生产 PG",
        engine: "postgres",
        host: "10.0.0.1",
        port: 5432,
        database: "mistyberry_prod",
        username: "readonly",
        passwordSecretReference: "personal:pg-prod",
        sqliteFilePath: null,
        redisDatabase: null,
        sslMode: "require",
        readOnly: true,
        version: 1,
        createdAt: "2026-12-29T00:00:00Z",
        updatedAt: "2026-12-29T00:00:00Z",
        envColor: "prod",
      },
    };

    const toolbarHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(DbTopToolbar, {
            activeTarget: pgTarget,
            activeDatabase: "mistyberry_prod",
            activeSchema: "billing",
            canQuery: true,
            canWrite: true,
            canManage: true,
            refreshBusy: false,
            redisTabMode: "keys",
          }),
      }),
    );

    // 顶栏包含连接/库/模式面包屑与环境胶囊，且仅保留 4 个高频动作按钮
    expect(toolbarHtml).toContain("核心生产 PG");
    expect(toolbarHtml).toContain("mistyberry_prod");
    expect(toolbarHtml).toContain("billing");
    expect(toolbarHtml).toContain("btn-new-connection");
    expect(toolbarHtml).toContain("btn-open-sqlite");
    expect(toolbarHtml).toContain("btn-new-sql-tab");
    expect(toolbarHtml).toContain("btn-refresh-all");
    // 原先堆砌在顶栏的低频按钮已彻底迁出
    expect(toolbarHtml).not.toContain("btn-open-import-export");
    expect(toolbarHtml).not.toContain("btn-open-structure-sync");
    expect(toolbarHtml).not.toContain("btn-open-data-sync");
    expect(toolbarHtml).not.toContain("btn-open-user-manager");
    expect(toolbarHtml).not.toContain("btn-open-server-monitor");
    expect(toolbarHtml).not.toContain("btn-new-table-tab");

    // 44px 活动栏渲染 4 个标准分区并反映激活与角标状态
    const railHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(DbActivityRail, {
            activeActivity: "tools",
            sidebarCollapsed: false,
            openTabsCount: 3,
            dirtyTabsCount: 1,
          }),
      }),
    );
    expect(railHtml).toContain("rail-activity-explorer");
    expect(railHtml).toContain("rail-activity-queries");
    expect(railHtml).toContain("rail-activity-tools");
    expect(railHtml).toContain("rail-activity-tabs");
    expect(railHtml).toContain('data-dirty="true"');

    // 工具箱侧栏分组收纳全部 9 项高阶功能
    const toolsHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(DbToolsSidebarPane, {
            activeTarget: pgTarget,
            hasRelationalTarget: true,
            canWrite: true,
          }),
      }),
    );
    for (const toolTestId of [
      "tool-structure-sync",
      "tool-data-sync",
      "tool-import-wizard",
      "tool-export-wizard",
      "tool-run-sql-file",
      "tool-new-table",
      "tool-er-diagram",
      "tool-user-manager",
      "tool-server-monitor",
    ]) {
      expect(toolsHtml).toContain(toolTestId);
    }

    // 已打开标签侧栏展示加载旋转态与脏数据标记
    const sampleTabs: RelationalWorkspaceTab[] = [
      {
        id: "tab_1",
        kind: "browse",
        title: "orders",
        targetKey: "conn:c1",
        targetLabel: "核心生产 PG",
        engine: "postgres",
        target: { connectionId: "c1" },
        readOnlyTarget: false,
        database: "mistyberry_prod",
        schema: "billing",
        table: "orders",
      },
    ];
    const openTabsHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(DbOpenTabsSidebarPane, {
            tabs: sampleTabs,
            activeTabId: "tab_1",
            busyTabIds: { tab_1: true },
            dirtyTabIds: { tab_1: true },
          }),
      }),
    );
    expect(openTabsHtml).toContain("db-spin");
    expect(openTabsHtml).toContain("未保存");
    expect(openTabsHtml).toContain("btn-close-clean-tabs");

    // 2.1.0 新增英文词条通过全局 t() 完整可达
    const prev = locale.value;
    try {
      locale.value = "en-US";
      expect(t("查询与历史")).toBe("Queries & History");
      expect(t("同步与工具箱")).toBe("Tools & Sync");
      expect(t("已打开标签")).toBe("Open Tabs");
      expect(t("密码认证方式")).toBe("Password authentication");
      expect(t("正在加载表结构…")).toBe("Loading table structure…");
    } finally {
      locale.value = prev;
    }
  });
});
