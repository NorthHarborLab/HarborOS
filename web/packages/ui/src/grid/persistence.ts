import { desktopFrameworkStorage } from "@desktop/sdk";
import type { VxeTableDefines } from "vxe-table";
import type { VxeTableGridOptions } from "./types";

const packagePath = /\/packages\/([^/]+)\/(?:[^/]+)\//;
const storage = { fixed: true, resizable: true, sort: true, visible: true } as const;
const storageKeyPrefix = "framework:grid-settings:v1:";

export async function saveGridSettings(
  gridId: string,
  columns: VxeTableDefines.CustomStoreData,
  presentation: GridPresentationSettings = {},
): Promise<void> {
  const frameworkStorage = desktopFrameworkStorage();
  if (!frameworkStorage) return;
  const storedPresentation = await loadGridPresentation(gridId);
  const nextPresentation = { ...storedPresentation, ...presentation };
  await frameworkStorage.set(
    storageKey(gridId),
    {
      version: 1,
      data: sanitizeGridStoreData(columns),
      ...nextPresentation,
    } satisfies StoredGridSettings,
    { ttlMs: null },
  );
}

export function stableGridColumns<Row extends object>(
  columns: VxeTableGridOptions<Row>["columns"],
  parentKey = "root",
): VxeTableGridOptions<Row>["columns"] {
  const normalized = columns?.map((column, index) => {
    const key =
      column.field ||
      column.type ||
      "__desktop_column_" +
        hash(
          parentKey +
            ":" +
            (column.title ?? "") +
            ":" +
            (column.slots?.default ?? "") +
            ":" +
            index,
        );
    const children = column.children?.length
      ? stableGridColumns<Row>(column.children, key)
      : column.children;
    if ((column.field || column.type) && children === column.children) return column;
    return {
      ...column,
      ...(!column.field && !column.type ? { field: key } : {}),
      ...(children ? { children } : {}),
    };
  });
  return normalized?.every((column, index) => column === columns?.[index]) ? columns : normalized;
}

interface StoredGridSettings {
  version: 1;
  data: VxeTableDefines.CustomStoreData;
  border?: boolean;
  density?: "comfortable" | "compact" | "standard";
  stripe?: boolean;
}

export type GridPresentationSettings = Pick<StoredGridSettings, "border" | "density" | "stripe">;

export async function loadGridPresentation(gridId: string): Promise<GridPresentationSettings> {
  const frameworkStorage = desktopFrameworkStorage();
  if (!frameworkStorage) return {};
  const stored = await frameworkStorage.get<StoredGridSettings>(storageKey(gridId));
  const value = stored?.value;
  const density = value?.density;
  return {
    ...(typeof value?.border === "boolean" ? { border: value.border } : {}),
    ...(density === "compact" || density === "standard" || density === "comfortable"
      ? { density }
      : {}),
    ...(typeof value?.stripe === "boolean" ? { stripe: value.stripe } : {}),
  };
}

export async function loadGridDensity(gridId: string): Promise<StoredGridSettings["density"]> {
  return (await loadGridPresentation(gridId)).density;
}

export function gridPersistenceScope(location: Pick<Location, "pathname" | "port">): string {
  const appId = packagePath.exec(location.pathname)?.[1];
  if (appId) return decodeURIComponent(appId);
  if (location.port) return `port-${location.port}`;
  return location.pathname.replace(/^\/+|\/+$/g, "").replace(/[^a-z0-9_-]+/gi, "-") || "shell";
}

export function persistentGridOptions<Row extends object>(
  options: VxeTableGridOptions<Row>,
  defaultId: string,
): Pick<VxeTableGridOptions<Row>, "customConfig" | "id"> {
  const configuredStorage = options.customConfig?.storage ?? storage;
  const frameworkStorage = configuredStorage === false ? undefined : desktopFrameworkStorage();
  return {
    id: options.id ?? defaultId,
    customConfig: {
      allowFixed: true,
      allowResizable: true,
      allowSort: true,
      allowVisible: true,
      immediate: false,
      mode: "modal",
      showFooter: true,
      showSortDragButton: true,
      showSortMoveButton: true,
      showSortPutButton: true,
      ...options.customConfig,
      storage: configuredStorage,
      ...(frameworkStorage
        ? {
            restoreStore: async ({ id }: { id: string }) => {
              try {
                const saved = await frameworkStorage.get<StoredGridSettings>(storageKey(id));
                return parseStoredGridSettings(saved?.value);
              } catch (error) {
                console.warn("Unable to restore desktop grid settings", error);
                return {};
              }
            },
            updateStore: async ({
              id,
              type,
              storeData,
            }: {
              id: string;
              type: VxeTableDefines.CustomEventType;
              storeData: VxeTableDefines.CustomStoreData;
            }) => {
              try {
                if (type === "reset") {
                  await frameworkStorage.remove(storageKey(id));
                  return;
                }
                await saveGridSettings(id, storeData);
              } catch (error) {
                console.warn("Unable to save desktop grid settings", error);
              }
            },
          }
        : {}),
    },
  };
}

export function persistentGridId<Row extends object>(
  options: VxeTableGridOptions<Row>,
  persistenceKey: string | undefined,
  location: Pick<Location, "pathname" | "port">,
): string {
  const identity = persistenceKey?.trim() || columnIdentity(options.columns) || "table";
  return `mistyberry:${gridPersistenceScope(location)}:${normalizeIdentity(identity)}`;
}

function columnIdentity<Row extends object>(columns: VxeTableGridOptions<Row>["columns"]): string {
  const parts: string[] = [];
  const visit = (items: NonNullable<VxeTableGridOptions<Row>["columns"]>): void => {
    for (const column of items) {
      parts.push(
        [column.field, column.title, column.type, column.slots?.default]
          .filter((value) => typeof value === "string" && value)
          .join("-"),
      );
      if (column.children?.length) visit(column.children);
    }
  };
  if (columns?.length) visit(columns);
  return parts.filter(Boolean).join("|");
}

function normalizeIdentity(value: string): string {
  const readable = value
    .toLowerCase()
    .replace(/[^a-z0-9_-]+/g, "-")
    .replace(/^-+|-+$/g, "")
    .slice(0, 48);
  return `${readable || "table"}-${hash(value)}`;
}

function hash(value: string): string {
  let result = 2_166_136_261;
  for (let index = 0; index < value.length; index += 1) {
    result ^= value.charCodeAt(index);
    result = Math.imul(result, 16_777_619);
  }
  return (result >>> 0).toString(36);
}

function storageKey(id: string): string {
  return `${storageKeyPrefix}${id}`;
}

function parseStoredGridSettings(value: unknown): VxeTableDefines.CustomStoreData {
  if (!isRecord(value) || value.version !== 1 || !isRecord(value.data)) return {};
  return sanitizeGridStoreData(value.data);
}

export function sanitizeGridStoreData(
  value: VxeTableDefines.CustomStoreData | Record<string, unknown>,
): VxeTableDefines.CustomStoreData {
  return {
    resizableData: numberRecord(value.resizableData),
    sortData: sortEntries(value.sortData),
    visibleData: booleanRecord(value.visibleData),
    fixedData: fixedRecord(value.fixedData),
  };
}

function numberRecord(value: unknown): Record<string, number> {
  if (!isRecord(value)) return {};
  return Object.fromEntries(
    Object.entries(value).filter(
      (entry): entry is [string, number] =>
        typeof entry[1] === "number" && Number.isFinite(entry[1]) && entry[1] > 0,
    ),
  );
}

function booleanRecord(value: unknown): Record<string, boolean> {
  if (!isRecord(value)) return {};
  return Object.fromEntries(
    Object.entries(value).filter(
      (entry): entry is [string, boolean] => typeof entry[1] === "boolean",
    ),
  );
}

function fixedRecord(value: unknown): NonNullable<VxeTableDefines.CustomStoreData["fixedData"]> {
  if (!isRecord(value)) return {};
  return Object.fromEntries(
    Object.entries(value).filter(
      (entry): entry is [string, "" | "left" | "right" | null] =>
        entry[1] === "" || entry[1] === "left" || entry[1] === "right" || entry[1] === null,
    ),
  );
}

function sortEntries(value: unknown, depth = 0): VxeTableDefines.CustomSortStoreObj[] {
  if (!Array.isArray(value) || depth > 12) return [];
  return value.slice(0, 500).flatMap((entry) => {
    if (!isRecord(entry) || typeof entry.k !== "string" || !entry.k) return [];
    const children = sortEntries(entry.c, depth + 1);
    return [{ k: entry.k, ...(children.length ? { c: children } : {}) }];
  });
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === "object" && !Array.isArray(value);
}
