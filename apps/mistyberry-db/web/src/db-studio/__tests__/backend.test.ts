import { useAppFeedback, useAppLoading } from "@mistyberry/desktop-sdk";
import { it, expect, vi } from "vitest";
import { createDbStudioApi, type MistyBerryDesktopClient } from "../api";
import { AUTO_COLLAPSE_WIDTH, COLLAPSED_SIDEBAR_WIDTH } from "../definitions/constants";
import { bytesToBase64, tryParseBase64ToBytes } from "../features/data/cellCodecAndMagic";
import { createDataWorkbenchApi } from "../features/data/dataApi";
import { dt } from "../features/data/dataLocale";
import { createSchemaApi } from "../features/schema/schemaApi";
import {
  createEmptyConnectionDraft,
  validateAndBuildConnectionPayload,
} from "../helpers/connectionForm";
import { executeWithWriteConfirmation } from "../helpers/writeConfirmation";
import { locale, t } from "../locale";

it("只把文件令牌交给后端，拒绝把路径用作档案令牌", async () => {
  const file = { grantToken: "grant-123", name: "demo.db", path: "/data/demo.db" };
  const openFile = vi.fn().mockResolvedValue(file);
  const request = vi.fn().mockResolvedValue({ status: 200, bodyText: "{}" });
  const api = createDbStudioApi({
    dialogs: { openFile },
    appBackend: { request },
  } as unknown as MistyBerryDesktopClient);
  const selected = await api.pickSqlite();
  await api.inspectSqlite(selected!.grantToken);
  expect(openFile).toHaveBeenCalledWith({ accept: [".db", ".sqlite", ".sqlite3"] });
  expect(request.mock.calls[0]?.[0].body).toEqual({ grantToken: file.grantToken });
  const draft = { ...createEmptyConnectionDraft("sqlite"), name: "demo" };
  expect(validateAndBuildConnectionPayload({ ...draft, sqliteFilePath: file.path }).ok).toBe(false);
  expect(validateAndBuildConnectionPayload({ ...draft, sqliteFilePath: file.grantToken }).ok).toBe(
    true,
  );
});

it("使用系统密钥引用创建档案，未提供选择器时仍可取消", async () => {
  const pickSecret = vi.fn().mockResolvedValue({ secretKey: "db-test" });
  const request = vi.fn().mockResolvedValue({ status: 200, bodyText: "{}" });
  const api = createDbStudioApi({
    dialogs: { pickSecret },
    appBackend: { request },
  } as unknown as MistyBerryDesktopClient);
  const passwordSecretReference = (await api.pickSecret())?.secretKey;
  await api.createConnection({ name: "demo", engine: "postgres", passwordSecretReference });
  expect(request.mock.calls[0]?.[0].body).toEqual({
    name: "demo",
    engine: "postgres",
    passwordSecretReference: "db-test",
  });
  expect(createDbStudioApi({ dialogs: {} } as MistyBerryDesktopClient).pickSecret()).toBeUndefined();
});

it("保留后端 428 与错误消息，在用户确认后仅重试一次", async () => {
  const request = vi
    .fn()
    .mockResolvedValueOnce({
      status: 428,
      bodyText: JSON.stringify({ code: "db_write_confirmation_required", message: "confirm" }),
    })
    .mockResolvedValueOnce({ status: 200, bodyText: '{"classification":"ddl"}' });
  const api = createDbStudioApi({ appBackend: { request } } as unknown as MistyBerryDesktopClient);
  const requestConfirmation = vi.fn().mockResolvedValue(true);
  const result = await executeWithWriteConfirmation({
    requestConfirmation,
    attempt: (confirmWrite) =>
      api.executeSql({ connectionId: "demo", sql: "DROP TABLE demo", confirmWrite }),
  });
  expect(result.confirmed).toBe(true);
  expect(requestConfirmation).toHaveBeenCalledWith("confirm");
  expect(request).toHaveBeenCalledTimes(2);
  expect(request.mock.calls[1]?.[0].body.confirmWrite).toBe(true);
});

it("语言切换同步到 API 请求并覆盖 1.2.0 布局与加载词条", async () => {
  const request = vi.fn().mockResolvedValue({ status: 200, bodyText: '{"items":[],"total":0}' });
  try {
    expect(COLLAPSED_SIDEBAR_WIDTH).toBe(52);
    expect(AUTO_COLLAPSE_WIDTH).toBe(640);
    locale.value = "en-US";
    expect(t("新建连接")).toBe("New connection");
    expect(t("数据库连接快捷栏")).toBe("Database connections rail");
    expect(t("已配置连接快捷切换")).toBe("Quick switch connections");
    expect(t("正在加载数据库连接…")).toBe("Loading database connections…");
    expect(t("正在刷新连接与对象…")).toBe("Refreshing connections and objects…");
    expect(t("未能读取对象列表")).toBe("Objects unavailable");
    expect(t("选择连接或新建 SQL 查询")).toBe("Select a connection or start a query");
    await createDbStudioApi({
      appBackend: { request },
    } as unknown as MistyBerryDesktopClient).listConnections();
    expect(request.mock.calls[0]?.[0].headers["Accept-Language"]).toBe("en-US");
  } finally {
    locale.value = "zh-CN";
  }
});

it("通过宿主 useAppFeedback 转发错误与操作反馈，并使用 100ms 防闪烁 useAppLoading", async () => {
  vi.useFakeTimers();
  try {
    const tipError = vi.fn().mockResolvedValue(undefined);
    const tipSuccess = vi.fn().mockResolvedValue(undefined);
    const tipWarning = vi.fn().mockResolvedValue(undefined);
    const feedback = useAppFeedback({
      tip: {
        show: vi.fn(),
        info: vi.fn(),
        success: tipSuccess,
        warning: tipWarning,
        error: tipError,
        failed: vi.fn(),
      },
      message: {
        show: vi.fn(),
        info: vi.fn(),
        success: vi.fn(),
        warning: vi.fn(),
        error: vi.fn(),
        failed: vi.fn(),
        question: vi.fn(),
        confirm: vi.fn(),
      },
    });

    await feedback.notifyError(new Error("连接超时"), "加载失败");
    expect(tipError).toHaveBeenCalledWith("连接超时");
    await feedback.tip.success("已创建连接档案");
    expect(tipSuccess).toHaveBeenCalledWith("已创建连接档案");
    await feedback.tip.warning("请输入需要执行的 SQL 语句");
    expect(tipWarning).toHaveBeenCalledWith("请输入需要执行的 SQL 语句");

    const loading = useAppLoading({ delayMs: 100 });
    let resolveWork!: () => void;
    const pending = loading.withLoading(
      () =>
        new Promise<void>((resolve) => {
          resolveWork = resolve;
        }),
      "Loading…",
    );
    expect(loading.isLoading.value).toBe(true);
    expect(loading.visible.value).toBe(false);

    vi.advanceTimersByTime(100);
    expect(loading.visible.value).toBe(true);
    expect(loading.text.value).toBe("Loading…");

    resolveWork();
    await pending;
    expect(loading.isLoading.value).toBe(false);
    expect(loading.visible.value).toBe(false);
  } finally {
    vi.useRealTimers();
  }
});

it("MistyBerry DB 2.0 双语字典全合并且 Data / Schema /v2 API 统一透传语言与 428 写门控", async () => {
  const request = vi
    .fn()
    .mockResolvedValueOnce({
      status: 200,
      bodyText: JSON.stringify({
        transactionId: "tx-1",
        engine: "sqlite",
        isolationLevel: "serializable",
        startedAt: "2026-12-29T00:00:00Z",
        statementCount: 0,
      }),
    })
    .mockResolvedValueOnce({
      status: 428,
      bodyText: JSON.stringify({
        code: "db_write_confirmation_required",
        message: "Confirm schema change",
      }),
    })
    .mockResolvedValueOnce({
      status: 200,
      bodyText: JSON.stringify({
        executed: true,
        requiresSqliteRebuild: true,
        sqlStatements: ['CREATE TABLE "users" ("id" INTEGER PRIMARY KEY);'],
        warnings: [],
      }),
    });

  const client = { appBackend: { request } } as unknown as MistyBerryDesktopClient;
  const dataApi = createDataWorkbenchApi(client);
  const schemaApi = createSchemaApi(client);

  try {
    locale.value = "en-US";
    // Merged entries from baseEnglish, DATA_EN_MESSAGES, and SCHEMA_EN_MESSAGES
    expect(t("结构同步")).toBe("Structure sync");
    expect(t("数据同步")).toBe("Data sync");
    expect(t("生产环境")).toBe("Production");
    expect(t("包含不区分大小写")).toBe("Contains (case-insensitive)");
    expect(t("物化视图")).toBe("Materialized Views");
    expect(dt("结果集导出完成")).toBe("Result set exported");

    const sampleBytes = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
    const prefixed = `base64:${bytesToBase64(sampleBytes)}`;
    expect(Array.from(tryParseBase64ToBytes(prefixed) ?? [])).toEqual(Array.from(sampleBytes));

    const tx = await dataApi.beginTransaction({
      connectionId: "c1",
      isolationLevel: "serializable",
    });
    expect(tx.transactionId).toBe("tx-1");
    expect(request.mock.calls[0]?.[0].headers["Accept-Language"]).toBe("en-US");
    expect(request.mock.calls[0]?.[0].path).toBe("/v2/transactions/begin");

    const requestConfirmation = vi.fn().mockResolvedValue(true);
    const saveOutcome = await executeWithWriteConfirmation({
      requestConfirmation,
      attempt: (confirmWrite) =>
        schemaApi.saveTableDesign({
          connectionId: "c1",
          isNewTable: true,
          confirmWrite,
          draft: {
            tableName: "users",
            columns: [
              {
                id: "col_1",
                name: "id",
                dataType: "INTEGER",
                notNull: true,
                primaryKeyOrder: 1,
                autoIncrement: true,
              },
            ],
            indexes: [],
            foreignKeys: [],
            uniqueKeys: [],
            checks: [],
            excludes: [],
            rules: [],
            triggers: [],
            partitions: { items: [] },
            options: {},
          },
        }),
    });
    expect(saveOutcome.confirmed).toBe(true);
    if (saveOutcome.confirmed) {
      expect(saveOutcome.value.executed).toBe(true);
      expect(saveOutcome.value.requiresSqliteRebuild).toBe(true);
    }
    expect(requestConfirmation).toHaveBeenCalledWith("Confirm schema change");
    expect(request.mock.calls[2]?.[0].body.confirmWrite).toBe(true);
  } finally {
    locale.value = "zh-CN";
  }
});
