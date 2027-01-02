import { t } from "../locale";
import { ENGINE_META } from "../definitions/constants";
import type {
  ConnectionFormDraft,
  ConnectionPasswordMode,
  DbEnvColor,
  DesktopDbConnection,
  DesktopDbConnectionInput,
  DesktopDbEngine,
} from "../definitions/types";

export function normalizeConnectionEnvColor(raw?: string | null): DbEnvColor {
  const clean = (raw ?? "").trim().toLowerCase();
  if (clean === "dev" || clean === "staging" || clean === "prod") {
    return clean;
  }
  return "none";
}

export function isAutoManagedDbSecretKey(secretKey?: string | null): boolean {
  const clean = (secretKey ?? "").trim();
  return /^mistyberry-db-[0-9a-f]{32}$/i.test(clean);
}

export function createEmptyConnectionDraft(
  engine: DesktopDbEngine = "postgres",
): ConnectionFormDraft {
  const meta = ENGINE_META[engine];
  return {
    name: "",
    engine,
    groupName: "",
    envColor: "none",
    host: engine === "sqlite" ? "" : "127.0.0.1",
    port: meta.defaultPort !== null ? String(meta.defaultPort) : "",
    database: "",
    username: "",
    passwordMode: "direct",
    password: "",
    passwordSecretReference: "",
    sqliteFilePath: "",
    redisDatabase: "0",
    sslMode: engine === "redis" ? "disable" : "prefer",
    readOnly: true,
  };
}

export function draftFromConnection(conn: DesktopDbConnection): ConnectionFormDraft {
  const existingRef = conn.passwordSecretReference ?? "";
  const isExplicitVaultRef =
    existingRef.trim().length > 0 && !isAutoManagedDbSecretKey(existingRef);
  return {
    id: conn.id,
    version: conn.version,
    name: conn.name,
    engine: conn.engine,
    groupName: conn.groupName ?? "",
    envColor: normalizeConnectionEnvColor(conn.envColor),
    host: conn.host ?? "",
    port: conn.port !== null ? String(conn.port) : "",
    database: conn.database ?? "",
    username: conn.username ?? "",
    passwordMode: isExplicitVaultRef ? "secret" : "direct",
    password: "",
    passwordSecretReference: existingRef,
    sqliteFilePath: conn.sqliteFilePath ?? "",
    redisDatabase: conn.redisDatabase !== null ? String(conn.redisDatabase) : "0",
    sslMode: conn.sslMode ?? "prefer",
    readOnly: conn.readOnly,
  };
}

/**
 * Counts visible form fields for a selected engine so `FormModal` switches to
 * a 2-column grid whenever visible items > 6 on desktop (> 720px).
 * - sqlite: name, engine, groupName, envColor, sqliteFilePath, readOnly = 6 fields (1 column)
 * - postgres / mysql: name, engine, groupName, envColor, host, port, database, username, password/secret, sslMode, readOnly = 11 fields (> 6 -> 2 columns)
 * - redis: name, engine, groupName, envColor, host, port, redisDatabase, username, password/secret, sslMode, readOnly = 11 fields (> 6 -> 2 columns)
 */
export function countVisibleConnectionFormFields(engine: DesktopDbEngine): number {
  if (engine === "sqlite") {
    return 6;
  }
  return 11;
}

export function validateAndBuildConnectionPayload(draft: ConnectionFormDraft):
  | {
      ok: true;
      payload: DesktopDbConnectionInput;
    }
  | {
      ok: false;
      error: string;
    } {
  const name = draft.name.trim();
  if (!name) {
    return { ok: false, error: t("连接名称不能为空") };
  }
  if (name.length > 100 || /[\0\r\n]/.test(name)) {
    return { ok: false, error: t("连接名称不能超过 100 字符或包含控制字符") };
  }

  const groupRaw = (draft.groupName ?? "").trim();
  if (groupRaw.length > 64 || /[\0\r\n]/.test(groupRaw)) {
    return { ok: false, error: t("连接分组名称不能超过 64 字符或包含控制字符") };
  }
  const groupName = groupRaw || null;

  const envRaw = (draft.envColor ?? "none").trim().toLowerCase();
  if (!["", "none", "dev", "staging", "prod"].includes(envRaw)) {
    return { ok: false, error: t("环境颜色标识无效") };
  }
  const envColor: DbEnvColor =
    envRaw === "dev" || envRaw === "staging" || envRaw === "prod" ? envRaw : "none";

  if (draft.engine === "sqlite") {
    if (!draft.sqliteFilePath || /[/\\\0\r\n]/.test(draft.sqliteFilePath)) {
      return { ok: false, error: t("请通过系统文件选择器授权 SQLite 文件") };
    }
    return {
      ok: true,
      payload: {
        name,
        engine: "sqlite",
        sqliteFilePath: draft.sqliteFilePath,
        readOnly: draft.readOnly,
        groupName,
        envColor,
      },
    };
  }

  const host = draft.host.trim();
  if (!host) {
    return {
      ok: false,
      error: t(
        `${ENGINE_META[draft.engine].label} 连接必须填写主机地址`,
        `Enter a host for ${ENGINE_META[draft.engine].label}`,
      ),
    };
  }
  if (host.length > 255 || /[\0\r\n]/.test(host)) {
    return { ok: false, error: t("主机地址格式无效") };
  }

  const rawPort = String(draft.port).trim();
  const defaultPort = ENGINE_META[draft.engine].defaultPort ?? 5432;
  const port = rawPort ? Number(rawPort) : defaultPort;
  if (!Number.isSafeInteger(port) || port < 1 || port > 65535) {
    return { ok: false, error: t("端口号必须为 1 至 65535 之间的整数") };
  }

  let redisDatabase: number | null = null;
  if (draft.engine === "redis") {
    const rawRedisDb = String(draft.redisDatabase).trim();
    const parsedDb = rawRedisDb === "" ? 0 : Number(rawRedisDb);
    if (!Number.isSafeInteger(parsedDb) || parsedDb < 0 || parsedDb > 63) {
      return { ok: false, error: t("Redis 逻辑库编号必须为 0 至 63 之间的整数") };
    }
    redisDatabase = parsedDb;
  }

  const database = draft.engine === "redis" ? null : draft.database.trim() || null;
  const username = draft.username.trim() || null;
  const sslMode = draft.sslMode.trim() || "prefer";

  const passwordMode: ConnectionPasswordMode = draft.passwordMode ?? "direct";
  const directPassword = draft.password ?? "";
  const cleanSecretRef = draft.passwordSecretReference.trim();

  if (
    cleanSecretRef &&
    (cleanSecretRef.length > 512 ||
      cleanSecretRef === "." ||
      cleanSecretRef === ".." ||
      /[\0\r\n]/.test(cleanSecretRef))
  ) {
    return { ok: false, error: t("密钥引用格式无效") };
  }

  const passwordSecretReference = cleanSecretRef || null;
  const payload: DesktopDbConnectionInput = {
    name,
    engine: draft.engine,
    host,
    port,
    database,
    username,
    passwordSecretReference,
    sqliteFilePath: null,
    redisDatabase,
    sslMode,
    readOnly: draft.readOnly,
    groupName,
    envColor,
  };

  if (passwordMode === "direct" && directPassword.length > 0) {
    payload.password = directPassword;
  }

  return {
    ok: true,
    payload,
  };
}
