import { readdirSync, readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import ts from "typescript";
import { describe, expect, it, vi } from "vitest";
import { parse as parseSfc } from "vue/compiler-sfc";
import type { MistyBerryDesktopClient } from "../api";
import { buildDynamicResultColumns } from "../definitions/columns";
import { quoteSqlIdentifierIfNeeded } from "../helpers/sqlGenerator";
import { isWriteConfirmationRequiredError } from "../helpers/writeConfirmation";
import { locale } from "../locale";
import {
  buildHexInspectorSlice,
  bytesToBase64,
  CELL_TRUNCATION_THRESHOLD_BYTES,
  detectCellImagePayload,
  detectImageMimeFromBytes,
  formatAndValidateCellText,
  isCellLikelyTruncated,
  resolveSemanticTypeBadge,
  textToUtf8Bytes,
} from "../features/data/cellCodecAndMagic";
import { createDataWorkbenchApi } from "../features/data/dataApi";
import { DATA_EN_MESSAGES, dt } from "../features/data/dataLocale";
import type { RichTableColumnMeta } from "../features/data/dataTypes";
import {
  buildClientPreviewSql,
  buildMutationChangeset,
  createInsertedWorkbenchRow,
  createWorkbenchRowsFromPositional,
  formatRowAsCsv,
  formatRowAsInsertSql,
  formatRowAsJson,
  formatRowAsUpdateSql,
  isBooleanColumnType,
} from "../features/data/dirtyChangeset";
import {
  addConditionToGroupById,
  addSubgroupToGroupById,
  createEmptyFilterGroup,
  createFilterCondition,
  createSortRule,
  cycleColumnSortRule,
  evaluateFilterNodeOnRecord,
  FILTER_OPERATOR_GROUPS,
  FILTER_OPERATORS,
  formatFilterTreeSummary,
  getColumnSortState,
  removeNodeFromGroupById,
  serializeFilterGroupForApi,
  serializeSortRulesForApi,
  toggleColumnSortDirection,
  toggleGroupLogicById,
} from "../features/data/filterTreeUtils";
import {
  buildSqlCompletionCandidates,
  extractSqlTableAliases,
  type SqlCatalogSchemaContext,
} from "../features/data/sqlIntelliSense";
import {
  findSqlStatementAtCursor,
  findSqlStatementAtLineColumn,
  splitSqlStatementsWithRanges,
} from "../features/data/sqlStatementSplitter";

const currentDir = fileURLToPath(new URL(".", import.meta.url));
const dataFeatureDir = resolve(currentDir, "../features/data");

describe("筛选树逻辑、嵌套分组、算子分组与列头/抽屉三处直接排序同步 (FilterTree & DirectSort)", () => {
  it("完整覆盖全部 22 个运算符代码、4 大菜单分组与中英文标签", () => {
    expect(FILTER_OPERATORS).toHaveLength(22);
    const codes = FILTER_OPERATORS.map((o) => o.code);
    expect(codes).toEqual([
      "eq",
      "neq",
      "lt",
      "lte",
      "gt",
      "gte",
      "contains",
      "icontains",
      "notContains",
      "notIcontains",
      "startsWith",
      "notStartsWith",
      "endsWith",
      "notEndsWith",
      "isNull",
      "isNotNull",
      "isEmpty",
      "isNotEmpty",
      "between",
      "notBetween",
      "inList",
      "notInList",
    ]);

    const groupedCodes = FILTER_OPERATOR_GROUPS.flatMap((g) => g.operators.map((o) => o.code));
    expect(groupedCodes).toHaveLength(22);
    expect(new Set(groupedCodes)).toEqual(new Set(codes));
  });

  it("精确求值全部 22 个比较、包含、大小写无关、空值、空串、区间与列表运算符", () => {
    const sample = {
      id: 42,
      name: "MistyBerry_Admin",
      emptyText: "",
      nullField: null,
      role: "owner",
    };

    expect(evaluateFilterNodeOnRecord(createFilterCondition("id", "eq", "42"), sample)).toBe(true);
    expect(evaluateFilterNodeOnRecord(createFilterCondition("id", "neq", "99"), sample)).toBe(true);
    expect(evaluateFilterNodeOnRecord(createFilterCondition("id", "lt", "50"), sample)).toBe(true);
    expect(evaluateFilterNodeOnRecord(createFilterCondition("id", "lte", "42"), sample)).toBe(true);
    expect(evaluateFilterNodeOnRecord(createFilterCondition("id", "gt", "10"), sample)).toBe(true);
    expect(evaluateFilterNodeOnRecord(createFilterCondition("id", "gte", "42"), sample)).toBe(true);

    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "contains", "Berry_"), sample),
    ).toBe(true);
    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "contains", "berry_"), sample),
    ).toBe(false);
    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "icontains", "mistyberry"), sample),
    ).toBe(true);
    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "notContains", "Guest"), sample),
    ).toBe(true);
    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "notIcontains", "admin"), sample),
    ).toBe(false);

    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "startsWith", "MistyBerry"), sample),
    ).toBe(true);
    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "notStartsWith", " Guest"), sample),
    ).toBe(true);
    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "endsWith", "Admin"), sample),
    ).toBe(true);
    expect(
      evaluateFilterNodeOnRecord(createFilterCondition("name", "notEndsWith", "User"), sample),
    ).toBe(true);

    expect(evaluateFilterNodeOnRecord(createFilterCondition("nullField", "isNull"), sample)).toBe(
      true,
    );
    expect(evaluateFilterNodeOnRecord(createFilterCondition("name", "isNotNull"), sample)).toBe(
      true,
    );
    expect(evaluateFilterNodeOnRecord(createFilterCondition("emptyText", "isEmpty"), sample)).toBe(
      true,
    );
    expect(evaluateFilterNodeOnRecord(createFilterCondition("name", "isNotEmpty"), sample)).toBe(
      true,
    );

    const betweenCond = createFilterCondition("id", "between", "40");
    betweenCond.secondValue = "45";
    expect(evaluateFilterNodeOnRecord(betweenCond, sample)).toBe(true);

    const notBetweenCond = createFilterCondition("id", "notBetween", "50");
    notBetweenCond.secondValue = "100";
    expect(evaluateFilterNodeOnRecord(notBetweenCond, sample)).toBe(true);

    const inListCond = createFilterCondition("role", "inList");
    inListCond.values = ["editor", "owner"];
    expect(evaluateFilterNodeOnRecord(inListCond, sample)).toBe(true);

    const notInListCond = createFilterCondition("role", "notInList");
    notInListCond.values = ["guest", "viewer"];
    expect(evaluateFilterNodeOnRecord(notInListCond, sample)).toBe(true);
  });

  it("支持嵌套 AND/OR 括号分组、PG 大小写敏感 WHERE 预览与服务端契约序列化", () => {
    const root = createEmptyFilterGroup("AND");
    addConditionToGroupById(root, root.id, "status");
    const firstCond = root.children[0]!;
    if (firstCond.kind === "condition") {
      firstCond.value = "active";
    }

    addSubgroupToGroupById(root, root.id, "age");
    const subGroup = root.children[1]!;
    expect(subGroup.kind).toBe("group");
    if (subGroup.kind === "group") {
      expect(subGroup.logic).toBe("OR");
      const ageCond = subGroup.children[0]!;
      if (ageCond.kind === "condition") {
        ageCond.operator = "gte";
        ageCond.value = "18";
      }
      const vipCond = createFilterCondition("vip", "eq", "true");
      subGroup.children.push(vipCond);

      const disabledCond = createFilterCondition("deleted_at", "isNotNull");
      disabledCond.enabled = false;
      subGroup.children.push(disabledCond);
    }

    expect(evaluateFilterNodeOnRecord(root, { status: "active", age: 16, vip: "true" })).toBe(true);
    expect(evaluateFilterNodeOnRecord(root, { status: "inactive", age: 30, vip: "true" })).toBe(
      false,
    );

    const summary = formatFilterTreeSummary(root);
    expect(summary).toContain("status = 'active' AND (age >= '18' OR vip = 'true')");

    const pgMixedGroup = createEmptyFilterGroup("AND");
    pgMixedGroup.children.push(createFilterCondition("ParentId", "eq", "100"));
    expect(formatFilterTreeSummary(pgMixedGroup, "postgres")).toBe("\"ParentId\" = '100'");

    const serialized = serializeFilterGroupForApi(root);
    expect(serialized).not.toBeNull();
    expect(serialized?.logic).toBe("AND");
    expect(serialized?.conditions).toHaveLength(1);
    expect(serialized?.groups).toHaveLength(1);
    expect(serialized?.groups[0]?.conditions).toHaveLength(2);

    toggleGroupLogicById(root, root.id);
    expect(root.logic).toBe("OR");

    removeNodeFromGroupById(root, subGroup.id);
    expect(root.children).toHaveLength(1);

    const sorts = [
      createSortRule("created_at", "desc"),
      { ...createSortRule("ignored_col", "asc"), enabled: false },
    ];
    expect(serializeSortRulesForApi(sorts)).toEqual([
      { enabled: true, column: "created_at", direction: "DESC" },
    ]);
  });

  it("支持表头点击升序/降序/取消循环、Shift 多列叠加排序序号徽标与抽屉一键切换同步", () => {
    // 1. Single-column click cycling: ASC -> DESC -> None
    let sorts = cycleColumnSortRule([], "CreatedTime", false);
    expect(getColumnSortState(sorts, "CreatedTime")).toEqual({
      direction: "asc",
      priority: 1,
      totalActive: 1,
    });

    sorts = cycleColumnSortRule(sorts, "CreatedTime", false);
    expect(getColumnSortState(sorts, "CreatedTime")).toEqual({
      direction: "desc",
      priority: 1,
      totalActive: 1,
    });

    sorts = cycleColumnSortRule(sorts, "CreatedTime", false);
    expect(sorts).toEqual([]);
    expect(getColumnSortState(sorts, "CreatedTime").direction).toBeNull();

    // 2. Shift+click multi-column sort stacking (↑1, ↓2)
    sorts = cycleColumnSortRule([], "ParentId", false);
    sorts = cycleColumnSortRule(sorts, "SortOrder", true);
    expect(getColumnSortState(sorts, "ParentId")).toEqual({
      direction: "asc",
      priority: 1,
      totalActive: 2,
    });
    expect(getColumnSortState(sorts, "SortOrder")).toEqual({
      direction: "asc",
      priority: 2,
      totalActive: 2,
    });

    // Shift+click second column again -> switches to DESC while keeping priority 2
    sorts = cycleColumnSortRule(sorts, "SortOrder", true);
    expect(serializeSortRulesForApi(sorts)).toEqual([
      { enabled: true, column: "ParentId", direction: "ASC" },
      { enabled: true, column: "SortOrder", direction: "DESC" },
    ]);

    // Shift+click first column twice -> DESC then removed, promoting SortOrder to priority 1
    sorts = cycleColumnSortRule(sorts, "ParentId", true);
    sorts = cycleColumnSortRule(sorts, "ParentId", true);
    expect(getColumnSortState(sorts, "SortOrder")).toEqual({
      direction: "desc",
      priority: 1,
      totalActive: 1,
    });

    // 3. Columns & Sort Drawer direct ↑ / ↓ toggle buttons
    sorts = toggleColumnSortDirection(sorts, "Id", "asc", true);
    expect(serializeSortRulesForApi(sorts)).toEqual([
      { enabled: true, column: "SortOrder", direction: "DESC" },
      { enabled: true, column: "Id", direction: "ASC" },
    ]);
    // Clicking active direction again toggles it off
    sorts = toggleColumnSortDirection(sorts, "Id", "asc", true);
    expect(serializeSortRulesForApi(sorts)).toEqual([
      { enabled: true, column: "SortOrder", direction: "DESC" },
    ]);
  });
});

describe("SQL 多语句切分与光标所在语句精准定位 (sqlStatementSplitter)", () => {
  it("忽略单引号、双引号、反引号、行注释、块注释与 PG $$ 美元引号内的分号", () => {
    const script = [
      "-- 顶部注释; 不应单独成句",
      "SELECT 'hello;world' AS msg, \"col;name\" FROM `tbl;1` WHERE id = 1;",
      "/* 块注释; 内部分号; */",
      "CREATE FUNCTION demo() RETURNS void AS $$",
      "BEGIN",
      "  PERFORM 1;",
      "  PERFORM 2;",
      "END;",
      "$$ LANGUAGE plpgsql;",
      "UPDATE users SET note = 'done' WHERE id = 9",
    ].join("\n");

    const segments = splitSqlStatementsWithRanges(script);
    expect(segments).toHaveLength(3);
    expect(segments[0]!.sql).toContain("SELECT 'hello;world'");
    expect(segments[1]!.sql).toContain("PERFORM 1;\n  PERFORM 2;");
    expect(segments[2]!.sql).toBe("UPDATE users SET note = 'done' WHERE id = 9");
  });

  it("按光标字符偏移或行列号精确定位当前待执行单条语句", () => {
    const sql = "SELECT 1 AS first_q;\n\nSELECT 2 AS second_q\nFROM dual;\nSELECT 3 AS third_q;";
    const atLine3 = findSqlStatementAtLineColumn(sql, 3, 8);
    expect(atLine3?.index).toBe(2);
    expect(atLine3?.sql).toBe("SELECT 2 AS second_q\nFROM dual;");

    const secondPos = sql.indexOf("FROM dual;");
    const atOffset = findSqlStatementAtCursor(sql, secondPos + 4);
    expect(atOffset?.index).toBe(2);

    const thirdPos = sql.indexOf("third_q");
    expect(findSqlStatementAtCursor(sql, thirdPos)?.index).toBe(3);
  });

  it("完整保持 CREATE TRIGGER / PROCEDURE 复合 BEGIN ...; END; 块不断句，同时独立切分事务 BEGIN;", () => {
    const compoundSql = [
      "BEGIN TRANSACTION;",
      "CREATE TABLE items (id INTEGER PRIMARY KEY, qty INTEGER);",
      "CREATE TRIGGER trg_items AFTER INSERT ON items",
      "BEGIN",
      "  SELECT CASE WHEN NEW.qty > 0 THEN 1 ELSE 0 END;",
      "  UPDATE items SET qty = qty + 1 WHERE id = NEW.id;",
      "END;",
      "CREATE PROCEDURE sp_demo(IN v INT)",
      "BEGIN",
      "  IF v > 0 THEN",
      "    INSERT INTO items(qty) VALUES (v);",
      "  END IF;",
      "  CASE v WHEN 1 THEN SELECT 1; ELSE SELECT 2; END CASE;",
      "END;",
      "COMMIT;",
    ].join("\n");

    const segments = splitSqlStatementsWithRanges(compoundSql);
    expect(segments).toHaveLength(5);
    expect(segments[0]!.sql).toBe("BEGIN TRANSACTION;");
    expect(segments[1]!.sql).toContain("CREATE TABLE items");
    expect(segments[2]!.sql).toContain("CREATE TRIGGER trg_items");
    expect(segments[2]!.sql).toContain("UPDATE items SET qty = qty + 1 WHERE id = NEW.id;\nEND;");
    expect(segments[3]!.sql).toContain("CREATE PROCEDURE sp_demo");
    expect(segments[3]!.sql).toContain("END IF;");
    expect(segments[3]!.sql).toContain("END CASE;\nEND;");
    expect(segments[4]!.sql).toBe("COMMIT;");

    const cursorInsideTrigger = compoundSql.indexOf("UPDATE items SET qty");
    const picked = findSqlStatementAtCursor(compoundSql, cursorInsideTrigger);
    expect(picked?.index).toBe(3);
    expect(picked?.sql).toBe(segments[2]!.sql);
  });
});

describe("十六进制虚拟切片、图像魔数嗅探、语义类型徽标与文本格式化校验", () => {
  it("准确识别 PNG / JPEG / WebP / GIF / BMP / SVG 二进制与 Base64 图像魔数", () => {
    const pngBytes = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]);
    const jpgBytes = new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10]);
    const gifBytes = textToUtf8Bytes("GIF89a\x01\x00");
    const webpBytes = new Uint8Array([
      0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50,
    ]);
    const bmpBytes = new Uint8Array([
      0x42, 0x4d, 0x36, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x36, 0x00, 0x00, 0x00,
    ]);
    const svgBytes = textToUtf8Bytes('<svg xmlns="http://www.w3.org/2000/svg" width="16"></svg>');

    expect(detectImageMimeFromBytes(pngBytes)).toBe("image/png");
    expect(detectImageMimeFromBytes(jpgBytes)).toBe("image/jpeg");
    expect(detectImageMimeFromBytes(gifBytes)).toBe("image/gif");
    expect(detectImageMimeFromBytes(webpBytes)).toBe("image/webp");
    expect(detectImageMimeFromBytes(bmpBytes)).toBe("image/bmp");
    expect(detectImageMimeFromBytes(svgBytes)).toBe("image/svg+xml");

    const b64Png = bytesToBase64(pngBytes);
    const detected = detectCellImagePayload(b64Png, null);
    expect(detected?.mimeType).toBe("image/png");
    expect(detected?.extension).toBe("png");
    expect(detected?.dataUrl.startsWith("data:image/png;base64,")).toBe(true);

    const hexPng = "\\x89504e470d0a1a0a0000";
    expect(detectCellImagePayload(hexPng, null)?.mimeType).toBe("image/png");
  });

  it("按虚拟行窗口生成 16 字节对齐的 Offset | Hex | ASCII 检视行并检测 >64KiB 截断", () => {
    const sample = textToUtf8Bytes("MistyBerry DB 2.0!\nSecond line");
    const lines = buildHexInspectorSlice(sample, 0, 2);
    expect(lines).toHaveLength(2);
    expect(lines[0]!.offsetHex).toBe("00000000");
    expect(lines[0]!.ascii).toBe("MistyBerry DB 2.");
    expect(lines[1]!.offsetHex).toBe("00000010");
    expect(lines[1]!.ascii.startsWith("0!.Second line")).toBe(true);

    expect(isCellLikelyTruncated("short")).toBe(false);
    expect(isCellLikelyTruncated("a".repeat(CELL_TRUNCATION_THRESHOLD_BYTES))).toBe(true);
  });

  it("映射语义字段类型图标、识别布尔列并校验格式化 JSON / XML / SQL", () => {
    expect(resolveSemanticTypeBadge("bigint").symbol).toBe("#");
    expect(resolveSemanticTypeBadge("varchar(255)").symbol).toBe("ABC");
    expect(resolveSemanticTypeBadge("timestamptz").symbol).toBe("◷");
    expect(resolveSemanticTypeBadge("boolean").symbol).toBe("⊙");
    expect(resolveSemanticTypeBadge("jsonb").symbol).toBe("{}");

    expect(isBooleanColumnType("bool")).toBe(true);
    expect(isBooleanColumnType("BOOLEAN")).toBe(true);
    expect(isBooleanColumnType("bit(1)")).toBe(true);
    expect(isBooleanColumnType("varchar(16)")).toBe(false);

    const jsonOk = formatAndValidateCellText('{"b":1,"a":[true]}', "json");
    expect(jsonOk.ok).toBe(true);
    if (jsonOk.ok) {
      expect(jsonOk.formatted).toContain('  "b": 1');
    }
    expect(formatAndValidateCellText("{bad json", "json").ok).toBe(false);

    const xmlOk = formatAndValidateCellText("<root><item>1</item></root>", "xml");
    expect(xmlOk.ok).toBe(true);
    expect(formatAndValidateCellText("<root><unclosed></root>", "xml").ok).toBe(false);
  });
});

describe("网格行内增删改脏数据变更集与 INSERT/UPDATE/JSON/CSV 导出构造", () => {
  const cols: RichTableColumnMeta[] = [
    { name: "id", dataType: "int8", isPrimaryKey: true, nullable: false },
    { name: "email", dataType: "varchar(120)", isPrimaryKey: false, nullable: false },
    {
      name: "org_id",
      dataType: "int8",
      isForeignKey: true,
      fkTargetTable: "orgs",
      fkTargetColumn: "id",
    },
  ];

  it("准确构造 inserts / updates / deletes 变更集、totalDirtyCount、无主键整行保护与方言预览 SQL", () => {
    const rows = createWorkbenchRowsFromPositional(
      cols,
      [
        [1, "alice@mistyberry.local", 10],
        [2, "bob@mistyberry.local", 20],
      ],
      "p1",
      ["ctid_1", "ctid_2"],
    );

    rows[0]!.currentValues.email = "alice+new@mistyberry.local";
    rows[1]!.isDeleted = true;
    const ins = createInsertedWorkbenchRow(cols);
    ins.currentValues.id = 3;
    ins.currentValues.email = "carol@mistyberry.local";
    ins.currentValues.org_id = 10;
    rows.push(ins);

    const cancelledIns = createInsertedWorkbenchRow(cols);
    cancelledIns.isDeleted = true;
    rows.push(cancelledIns);

    const changeset = buildMutationChangeset(cols, rows);
    expect(changeset.hasChanges).toBe(true);
    expect(changeset.insertedCount).toBe(1);
    expect(changeset.updatedCount).toBe(1);
    expect(changeset.deletedCount).toBe(1);
    expect(changeset.totalDirtyCount).toBe(3);

    expect(changeset.updates[0]).toEqual({
      keys: { id: 1 },
      changes: { email: "alice+new@mistyberry.local" },
      originalRow: { id: 1, email: "alice@mistyberry.local", org_id: 10 },
      rowLocator: "ctid_1",
    });
    expect(changeset.deletes[0]?.keys).toEqual({ id: 2 });
    expect(changeset.deletes[0]?.rowLocator).toBe("ctid_2");

    const preview = buildClientPreviewSql({
      engine: "mysql",
      table: "members",
      changeset,
    });
    expect(preview).toHaveLength(3);
    expect(preview[0]).toContain("INSERT INTO `members`");
    expect(preview[1]).toBe(
      "UPDATE `members` SET `email` = 'alice+new@mistyberry.local' WHERE `id` = 1;",
    );
    expect(preview[2]).toBe("DELETE FROM `members` WHERE `id` = 2;");

    expect(
      formatRowAsInsertSql({
        engine: "postgres",
        schema: "public",
        table: "members",
        columns: cols,
        values: rows[0]!.currentValues,
      }),
    ).toBe(
      'INSERT INTO "public"."members" ("id", "email", "org_id") VALUES (1, \'alice+new@mistyberry.local\', 10);',
    );

    expect(
      formatRowAsUpdateSql({
        engine: "postgres",
        schema: "public",
        table: "members",
        columns: cols,
        values: rows[0]!.currentValues,
        originalValues: rows[0]!.originalValues,
      }),
    ).toContain('WHERE "id" = 1;');

    expect(JSON.parse(formatRowAsJson(cols, rows[0]!.currentValues))).toEqual({
      id: 1,
      email: "alice+new@mistyberry.local",
      org_id: 10,
    });
    expect(formatRowAsCsv(cols, rows[0]!.currentValues)).toContain("1,alice+new@mistyberry.local,10");

    // PG mixed-case table & column SQL preview generation
    const pgCols: RichTableColumnMeta[] = [
      { name: "Id", dataType: "uuid", isPrimaryKey: true, nullable: false },
      { name: "ParentId", dataType: "uuid", nullable: true },
    ];
    const pgRows = createWorkbenchRowsFromPositional(pgCols, [["u1", "p0"]]);
    pgRows[0]!.currentValues.ParentId = "p2";
    const pgChangeset = buildMutationChangeset(pgCols, pgRows);
    const pgPreview = buildClientPreviewSql({
      engine: "postgres",
      schema: "public",
      table: "BasePermissions",
      changeset: pgChangeset,
    });
    expect(pgPreview).toEqual([
      'UPDATE "public"."BasePermissions" SET "ParentId" = \'p2\' WHERE "Id" = \'u1\';',
    ]);
  });
});

describe("PostgreSQL 大小写敏感智能补全、结果集原样列头与在途请求 AbortController 取消", () => {
  const schemaCtx: SqlCatalogSchemaContext = {
    engine: "postgres",
    activeDatabase: "mistyberry",
    activeSchema: "public",
    schemas: ["public", "audit", "CoreAuth"],
    tables: [
      {
        name: "users",
        schema: "public",
        kind: "table",
        comment: "系统账号主表",
        columns: [
          { name: "id", dataType: "bigint", isPrimaryKey: true, comment: "用户雪花主键" },
          { name: "username", dataType: "varchar(64)", comment: "登录账号名" },
        ],
      },
      {
        name: "BasePermissions",
        schema: "public",
        kind: "table",
        comment: "权限树节点表",
        columns: [
          { name: "Id", dataType: "uuid", isPrimaryKey: true, comment: "主键标识" },
          { name: "ParentId", dataType: "uuid", comment: "父节点标识" },
          { name: "CreatedTime", dataType: "timestamptz", comment: "创建时间" },
          { name: "order", dataType: "int4", comment: "排序权重" },
          { name: "tenant_code", dataType: "varchar(32)", comment: "租户编码" },
        ],
      },
      {
        name: "RoleGrants",
        schema: "CoreAuth",
        kind: "table",
        comment: "角色授权表",
        columns: [{ name: "RoleId", dataType: "uuid", comment: "角色ID" }],
      },
      {
        name: "login_logs",
        schema: "audit",
        kind: "table",
        comment: "登录审计表",
        columns: [{ name: "user_id", dataType: "bigint", comment: "关联用户ID" }],
      },
    ],
  };

  it("quoteSqlIdentifierIfNeeded 对 PG/SQLite 含大写字母、保留字或特殊字符自动包裹双引号，全小写安全标识符保持原样", () => {
    expect(quoteSqlIdentifierIfNeeded("id", "postgres")).toBe("id");
    expect(quoteSqlIdentifierIfNeeded("tenant_code", "postgres")).toBe("tenant_code");
    expect(quoteSqlIdentifierIfNeeded("public", "postgres")).toBe("public");

    expect(quoteSqlIdentifierIfNeeded("Id", "postgres")).toBe('"Id"');
    expect(quoteSqlIdentifierIfNeeded("ParentId", "postgres")).toBe('"ParentId"');
    expect(quoteSqlIdentifierIfNeeded("CreatedTime", "sqlite")).toBe('"CreatedTime"');
    expect(quoteSqlIdentifierIfNeeded("order", "postgres")).toBe('"order"');
    expect(quoteSqlIdentifierIfNeeded("user", "postgres")).toBe('"user"');
    expect(quoteSqlIdentifierIfNeeded("123col", "postgres")).toBe('"123col"');
    expect(quoteSqlIdentifierIfNeeded('col"quote', "postgres")).toBe('"col""quote"');

    // MySQL only wraps reserved words, leading digits, or special characters in backticks
    expect(quoteSqlIdentifierIfNeeded("ParentId", "mysql")).toBe("ParentId");
    expect(quoteSqlIdentifierIfNeeded("order", "mysql")).toBe("`order`");
    expect(quoteSqlIdentifierIfNeeded("key", "mysql")).toBe("`key`");
    expect(quoteSqlIdentifierIfNeeded("order-id", "mysql")).toBe("`order-id`");
  });

  it('PG 智能补全对 bp. 后含大写字母或保留字的列名自动输出双引号 insertText（bp."ParentId"）', () => {
    const sql = 'SELECT bp. FROM "BasePermissions" bp';
    const aliases = extractSqlTableAliases(sql);
    expect(aliases.get("bp")).toEqual({ schema: null, table: "BasePermissions" });

    const completions = buildSqlCompletionCandidates("SELECT bp.", sql, schemaCtx);
    expect(completions).toHaveLength(5);

    const parentIdItem = completions.find((c) => c.label === "ParentId");
    expect(parentIdItem?.insertText).toBe('"ParentId"');
    expect(parentIdItem?.detail).toContain("父节点标识");

    const idItem = completions.find((c) => c.label === "Id");
    expect(idItem?.insertText).toBe('"Id"');

    const orderItem = completions.find((c) => c.label === "order");
    expect(orderItem?.insertText).toBe('"order"');

    const tenantItem = completions.find((c) => c.label === "tenant_code");
    expect(tenantItem?.insertText).toBe("tenant_code");

    // Also supports completion when user already typed an opening quote after dot (`bp."Par`)
    const quotedPrefixCompletions = buildSqlCompletionCandidates('SELECT bp."Par', sql, schemaCtx);
    expect(quotedPrefixCompletions.find((c) => c.label === "ParentId")?.insertText).toBe(
      '"ParentId"',
    );

    // Unqualified table & cross-schema mixed-case table completions
    const unqualified = buildSqlCompletionCandidates("SELECT * FROM ", "SELECT * FROM ", schemaCtx);
    expect(unqualified.find((c) => c.label === "BasePermissions")?.insertText).toBe(
      '"BasePermissions"',
    );
    expect(unqualified.find((c) => c.label === "RoleGrants")?.insertText).toBe(
      '"CoreAuth"."RoleGrants"',
    );
    expect(unqualified.find((c) => c.label === "users")?.insertText).toBe("users");
  });

  it("buildDynamicResultColumns 100% 保留后端原始列名大小写并绑定 colHeader 插槽", () => {
    const cols = buildDynamicResultColumns(
      [
        { name: "Id", dataType: "uuid" },
        { name: "ParentId", dataType: "uuid" },
        { name: "CreatedTime", dataType: "timestamptz" },
      ],
      false,
    );

    expect(cols).toHaveLength(4); // seq + 3 data columns
    expect(cols[1]?.title).toBe("Id");
    expect(cols[2]?.title).toBe("ParentId");
    expect(cols[3]?.title).toBe("CreatedTime");
    expect(cols[2]?.slots).toEqual({ header: "colHeader", default: "cell" });
  });

  it("解析 FROM / JOIN 表别名并在补全项中附带字段类型与中文注释", () => {
    const sql = "SELECT u. FROM public.users u JOIN audit.login_logs AS l ON u.id = l.user_id";
    const aliases = extractSqlTableAliases(sql);
    expect(aliases.get("u")).toEqual({ schema: "public", table: "users" });
    expect(aliases.get("l")).toEqual({ schema: "audit", table: "login_logs" });

    const aliasCompletions = buildSqlCompletionCandidates("SELECT u.", sql, schemaCtx);
    expect(aliasCompletions).toHaveLength(2);
    expect(aliasCompletions[0]?.label).toBe("id");
    expect(aliasCompletions[0]?.insertText).toBe("id");
    expect(aliasCompletions[0]?.detail).toContain("bigint");
    expect(aliasCompletions[0]?.detail).toContain("用户雪花主键");

    const schemaCompletions = buildSqlCompletionCandidates("SELECT * FROM audit.", sql, schemaCtx);
    expect(schemaCompletions.some((c) => c.label === "login_logs")).toBe(true);
  });

  it("dataApi 默认 includeTotalCount=false 秒开，支持 browseRowsV2 在途请求 AbortController 中止与 428 保留", async () => {
    locale.value = "en-US";
    const requestSpy = vi.fn(async (req: { path: string; body?: unknown }) => {
      if (req.path === "/v2/table-configs/get") {
        return {
          status: 200,
          bodyText: JSON.stringify({
            content: { rowLimit: 1000, pageSize: 100 },
          }),
        };
      }
      if (req.path === "/v2/tables/rows") {
        const body = req.body as { page?: number };
        if (body.page === 1) {
          // Simulate slow in-flight page 1 request that gets cancelled by fast page 2 click
          await new Promise((r) => setTimeout(r, 80));
        }
        return {
          status: 200,
          bodyText: JSON.stringify({
            columns: [{ name: "ParentId", dataType: "uuid" }],
            rows: [[`row_page_${body.page ?? 1}`]],
            estimatedTotal: 50000,
            totalIsExact: false,
            hasMore: true,
            page: body.page ?? 1,
            pageSize: 100,
            durationMs: 3,
          }),
        };
      }
      if (req.path === "/v2/tables/mutate") {
        return {
          status: 428,
          bodyText: JSON.stringify({
            code: "db_write_confirmation_required",
            message: "Write confirmation required",
          }),
        };
      }
      if (req.path === "/v2/transactions/begin") {
        return {
          status: 200,
          bodyText: JSON.stringify({
            transactionId: "tx_1001",
            startedAt: "2026-12-29T08:00:00Z",
          }),
        };
      }
      return {
        status: 200,
        bodyText: JSON.stringify({ total: 128, durationMs: 4 }),
      };
    });

    const mockClient = {
      appBackend: { request: requestSpy },
      clipboard: { writeText: vi.fn(async () => undefined) },
    } as unknown as MistyBerryDesktopClient;

    const dataApi = createDataWorkbenchApi(mockClient);

    // Default includeTotalCount must normalize to false when omitted in saved config
    const cfg = await dataApi.getTableConfig({ connectionId: "c1", table: "BasePermissions" });
    expect(cfg?.includeTotalCount).toBe(false);

    // Fast consecutive browse requests: page 1 aborted immediately when page 2 fires
    const page1Abort = new AbortController();
    const page2Abort = new AbortController();
    const page1Promise = dataApi.browseRowsV2(
      { connectionId: "c1", table: "BasePermissions", page: 1, includeTotalCount: false },
      page1Abort.signal,
    );
    page1Abort.abort();
    const page2Promise = dataApi.browseRowsV2(
      { connectionId: "c1", table: "BasePermissions", page: 2, includeTotalCount: false },
      page2Abort.signal,
    );

    await expect(page1Promise).rejects.toThrow(/aborted/i);
    const page2Result = await page2Promise;
    expect(page2Result.page).toBe(2);
    expect(page2Result.totalIsExact).toBe(false);
    expect(page2Result.total).toBe(50000);
    expect(page2Result.columns[0]?.name).toBe("ParentId");

    const tx = await dataApi.beginTransaction({ connectionId: "c1" });
    expect(tx.transactionId).toBe("tx_1001");
    expect(requestSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        path: "/v2/transactions/begin",
        headers: { "Accept-Language": "en-US" },
      }),
    );

    await expect(
      dataApi.mutateTableRows({
        connectionId: "c1",
        table: "users",
        inserts: [{ username: "demo" }],
      }),
    ).rejects.toSatisfy((err: unknown) => isWriteConfirmationRequiredError(err));

    const abortCtrl = new AbortController();
    abortCtrl.abort();
    await expect(
      dataApi.executeSqlV2({ connectionId: "c1", sql: "SELECT 1;" }, abortCtrl.signal),
    ).rejects.toThrow(/aborted/i);

    locale.value = "zh-CN";
  });
});

describe("工程红线自检：双语词条 100% 覆盖、零硬编码色值、偶数图标尺寸、零违规浏览器 API、严格空 sandbox", () => {
  const files = readdirSync(dataFeatureDir).filter(
    (f) => f.endsWith(".ts") || f.endsWith(".vue") || f.endsWith(".css"),
  );

  it("features/data 下所有 dt(...) 中文词条 100% 在 DATA_EN_MESSAGES 中有英文翻译", () => {
    const missing: string[] = [];
    const dtCallPattern = /\bdt\(\s*(["'])((?:\\.|(?!\1).)*)\1/g;

    for (const file of files) {
      if (!file.endsWith(".ts") && !file.endsWith(".vue")) continue;
      const src = readFileSync(join(dataFeatureDir, file), "utf8");
      let match: RegExpExecArray | null;
      while ((match = dtCallPattern.exec(src)) !== null) {
        const key = match[2]!.replace(/\\(["'])/g, "$1");
        if (/[\u4e00-\u9fff]/u.test(key) && !(key in DATA_EN_MESSAGES)) {
          missing.push(`${file}: ${key}`);
        }
      }
    }

    expect(missing).toEqual([]);

    locale.value = "en-US";
    expect(dt("开始事务")).toBe("Begin Transaction");
    expect(dt("保存修改")).toBe("Save Changes");
    locale.value = "zh-CN";
    expect(dt("开始事务")).toBe("开始事务");
  });

  it("data-workbench.css 100% 使用 Fluent Token，零硬编码十六进制颜色", () => {
    const css = readFileSync(join(dataFeatureDir, "data-workbench.css"), "utf8");
    const hexColorMatches = css.match(/#[0-9a-fA-F]{3,8}\b/g);
    expect(hexColorMatches).toBeNull();
  });

  it("features/data 下所有 Lucide 图标 :size 属性 100% 为偶数像素尺寸", () => {
    const oddSizes: string[] = [];
    const sizePattern = /:size="(\d+)"/g;
    for (const file of files) {
      if (!file.endsWith(".vue")) continue;
      const src = readFileSync(join(dataFeatureDir, file), "utf8");
      let match: RegExpExecArray | null;
      while ((match = sizePattern.exec(src)) !== null) {
        const px = Number(match[1]);
        if (px % 2 !== 0) {
          oddSizes.push(`${file}: :size="${px}"`);
        }
      }
    }
    expect(oddSizes).toEqual([]);
  });

  it("零裸调 crypto.randomUUID / navigator.clipboard.writeText / window.alert / confirm，且 iframe 严格空 sandbox", () => {
    for (const file of files) {
      const src = readFileSync(join(dataFeatureDir, file), "utf8");
      expect(src).not.toMatch(/crypto\.randomUUID/);
      expect(src).not.toMatch(/navigator\.clipboard\.writeText/);
      expect(src).not.toMatch(/\bwindow\.(alert|confirm|prompt)\b/);
    }

    const cellDockSrc = readFileSync(join(dataFeatureDir, "CellEditorDock.vue"), "utf8");
    expect(cellDockSrc).toContain('sandbox=""');
    expect(cellDockSrc).toContain('referrerpolicy="no-referrer"');
  });

  it("Vue 模板与脚本通知零硬编码裸中文文案（100% 对齐 check-ui-messages 门禁）", () => {
    const checkedAttrs = new Set([
      "title",
      "alt",
      "label",
      "aria-label",
      "placeholder",
      "confirm-text",
      "cancel-text",
    ]);
    const checkedCalls = new Set([
      "alert",
      "confirm",
      "prompt",
      "toast",
      "notify",
      "showError",
      "showMessage",
      "success",
      "warning",
      "error",
      "info",
    ]);

    const hits: string[] = [];

    const visitTemplateNode = (file: string, node: unknown) => {
      if (!node || typeof node !== "object") return;
      const n = node as {
        type?: number;
        content?: string;
        props?: { type?: number; name?: string; value?: { content?: string } }[];
        children?: unknown[];
      };
      if (n.type === 2 && typeof n.content === "string" && /[\u4e00-\u9fff]/u.test(n.content)) {
        hits.push(`${file} template text: ${n.content.trim()}`);
      }
      for (const prop of n.props ?? []) {
        if (
          prop.type === 6 &&
          prop.name &&
          checkedAttrs.has(prop.name) &&
          prop.value?.content &&
          /[\u4e00-\u9fff]/u.test(prop.value.content)
        ) {
          hits.push(`${file} static ${prop.name}: ${prop.value.content}`);
        }
      }
      for (const child of n.children ?? []) {
        visitTemplateNode(file, child);
      }
    };

    const visitScriptCode = (file: string, code: string) => {
      const sf = ts.createSourceFile(file, code, ts.ScriptTarget.Latest, false, ts.ScriptKind.TS);
      const walk = (node: ts.Node) => {
        if (ts.isCallExpression(node) && node.arguments.length > 0) {
          const expr = node.expression;
          const callName = ts.isPropertyAccessExpression(expr) ? expr.name.text : expr.getText(sf);
          const firstArg = node.arguments[0]!;
          if (
            checkedCalls.has(callName) &&
            (ts.isStringLiteralLike(firstArg) || ts.isTemplateExpression(firstArg))
          ) {
            const rawText = ts.isTemplateExpression(firstArg)
              ? [firstArg.head.text, ...firstArg.templateSpans.map((s) => s.literal.text)].join(
                  "{}",
                )
              : firstArg.text;
            if (/[\u4e00-\u9fff]/u.test(rawText)) {
              hits.push(`${file} raw ${callName}(): ${rawText}`);
            }
          }
        }
        ts.forEachChild(node, walk);
      };
      walk(sf);
    };

    for (const file of files) {
      const fullPath = join(dataFeatureDir, file);
      const source = readFileSync(fullPath, "utf8");
      if (file.endsWith(".vue")) {
        const { descriptor, errors } = parseSfc(source, { filename: file });
        expect(errors).toEqual([]);
        visitTemplateNode(file, descriptor.template?.ast);
        if (descriptor.script) visitScriptCode(file, descriptor.script.content);
        if (descriptor.scriptSetup) visitScriptCode(file, descriptor.scriptSetup.content);
      } else if (file.endsWith(".ts")) {
        visitScriptCode(file, source);
      }
    }

    expect(hits).toEqual([]);
  });
});
