import { t } from "../locale";
import type { DesktopDbEngine } from "@mistyberry/desktop-sdk";

export const DEFAULT_SIDEBAR_WIDTH = 296;
export const MIN_SIDEBAR_WIDTH = 230;
export const MAX_SIDEBAR_WIDTH = 520;
export const ACTIVITY_RAIL_WIDTH = 44;
export const COLLAPSED_SIDEBAR_WIDTH = 52;
export const AUTO_COLLAPSE_WIDTH = 640;
export const SIDEBAR_WIDTH_STORAGE_KEY = "mistyberry:db-studio:sidebar-width:v1";
export const SIDEBAR_COLLAPSED_STORAGE_KEY = "mistyberry:db-studio:sidebar-collapsed:v1";
export const SIDEBAR_ACTIVITY_STORAGE_KEY = "mistyberry:db-studio:sidebar-activity:v1";

export const SQL_MAX_ROWS_OPTIONS = [100, 200, 500, 1000, 5000] as const;
export const SQL_TIMEOUT_OPTIONS = [15, 30, 60, 120] as const;
export const TABLE_PAGE_SIZES = [20, 50, 100, 200, 500] as const;

export const SSL_MODE_OPTIONS = [
  {
    value: "prefer",
    get label() {
      return t("prefer（优先加密）");
    },
  },
  {
    value: "disable",
    get label() {
      return t("disable（明文传输）");
    },
  },
  {
    value: "require",
    get label() {
      return t("require（强制 TLS）");
    },
  },
  {
    value: "verify-ca",
    get label() {
      return t("verify-ca（校验证书链）");
    },
  },
  {
    value: "verify-full",
    get label() {
      return t("verify-full（校验主机名与证书）");
    },
  },
] as const;

export const TABLE_FILTER_OPERATORS = [
  {
    value: "eq",
    get label() {
      return t("= 等于");
    },
    needsValue: true,
  },
  {
    value: "neq",
    get label() {
      return t("<> 不等于");
    },
    needsValue: true,
  },
  {
    value: "contains",
    get label() {
      return t("包含 (LIKE %x%");
    },
    needsValue: true,
  },
  {
    value: "starts_with",
    get label() {
      return t("前缀 (LIKE x%");
    },
    needsValue: true,
  },
  {
    value: "ends_with",
    get label() {
      return t("后缀 (LIKE %x");
    },
    needsValue: true,
  },
  {
    value: "gt",
    get label() {
      return t("> 大于");
    },
    needsValue: true,
  },
  {
    value: "gte",
    get label() {
      return t(">= 大于等于");
    },
    needsValue: true,
  },
  {
    value: "lt",
    get label() {
      return t("< 小于");
    },
    needsValue: true,
  },
  {
    value: "lte",
    get label() {
      return t("<= 小于等于");
    },
    needsValue: true,
  },
  {
    value: "is_null",
    get label() {
      return t("IS NULL 为空");
    },
    needsValue: false,
  },
  {
    value: "is_not_null",
    get label() {
      return t("IS NOT NULL 非空");
    },
    needsValue: false,
  },
] as const;

export const REDIS_KEY_TYPES = ["string", "hash", "list", "set", "zset"] as const;

export const ENV_COLOR_OPTIONS = [
  {
    value: "none",
    tone: "neutral",
    get label() {
      return t("无标识");
    },
    get badgeLabel() {
      return "";
    },
  },
  {
    value: "dev",
    tone: "success",
    get label() {
      return t("开发环境（绿）");
    },
    get badgeLabel() {
      return t("开发环境");
    },
  },
  {
    value: "staging",
    tone: "warning",
    get label() {
      return t("预发环境（橙）");
    },
    get badgeLabel() {
      return t("预发环境");
    },
  },
  {
    value: "prod",
    tone: "danger",
    get label() {
      return t("生产环境（红）");
    },
    get badgeLabel() {
      return t("生产环境");
    },
  },
] as const;

export const ENGINE_META: Record<
  DesktopDbEngine,
  {
    label: string;
    shortLabel: string;
    defaultPort: number | null;
    monacoLanguage: "sql" | "pgsql" | "mysql";
    isRelational: boolean;
  }
> = {
  sqlite: {
    label: "SQLite",
    shortLabel: "SQLite",
    defaultPort: null,
    monacoLanguage: "sql",
    isRelational: true,
  },
  postgres: {
    label: "PostgreSQL",
    shortLabel: "PG",
    defaultPort: 5432,
    monacoLanguage: "pgsql",
    isRelational: true,
  },
  mysql: {
    label: "MySQL / MariaDB",
    shortLabel: "MySQL",
    defaultPort: 3306,
    monacoLanguage: "mysql",
    isRelational: true,
  },
  redis: {
    label: "Redis",
    shortLabel: "Redis",
    defaultPort: 6379,
    monacoLanguage: "sql",
    isRelational: false,
  },
};
