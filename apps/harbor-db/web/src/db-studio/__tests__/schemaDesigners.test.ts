import { describe, expect, it, vi } from "vitest";
import type { HarborDesktopClient } from "../api";
import { locale } from "../locale";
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
            currentDatabase: "harbor",
            currentSchema: "public",
            databases: [{ name: "harbor", isCurrent: true, schemas: [{ name: "public" }] }],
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
    } as unknown as HarborDesktopClient;

    const api = createSchemaApi(fakeClient);

    const hierarchy = await api.fetchCatalogHierarchy({ connectionId: "c1" }, "postgres");
    expect(hierarchy.databases[0]?.name).toBe("harbor");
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
});
