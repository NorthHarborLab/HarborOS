import { it, expect, vi } from "vitest";
import { createDbStudioApi, type HarborDesktopClient } from "../api";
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
  } as unknown as HarborDesktopClient);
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
  } as unknown as HarborDesktopClient);
  const passwordSecretReference = (await api.pickSecret())?.secretKey;
  await api.createConnection({ name: "demo", engine: "postgres", passwordSecretReference });
  expect(request.mock.calls[0]?.[0].body).toEqual({
    name: "demo",
    engine: "postgres",
    passwordSecretReference: "db-test",
  });
  expect(createDbStudioApi({ dialogs: {} } as HarborDesktopClient).pickSecret()).toBeUndefined();
});

it("保留后端 428 与错误消息，在用户确认后仅重试一次", async () => {
  const request = vi
    .fn()
    .mockResolvedValueOnce({
      status: 428,
      bodyText: JSON.stringify({ code: "db_write_confirmation_required", message: "confirm" }),
    })
    .mockResolvedValueOnce({ status: 200, bodyText: '{"classification":"ddl"}' });
  const api = createDbStudioApi({ appBackend: { request } } as unknown as HarborDesktopClient);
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

it("语言切换同步到 API 请求", async () => {
  const request = vi.fn().mockResolvedValue({ status: 200, bodyText: '{"items":[],"total":0}' });
  try {
    locale.value = "en-US";
    expect(t("新建连接")).toBe("New connection");
    await createDbStudioApi({
      appBackend: { request },
    } as unknown as HarborDesktopClient).listConnections();
    expect(request.mock.calls[0]?.[0].headers["Accept-Language"]).toBe("en-US");
  } finally {
    locale.value = "zh-CN";
  }
});
