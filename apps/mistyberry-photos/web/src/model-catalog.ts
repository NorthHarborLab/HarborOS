const ids = ["tiny", "ssd", "landmark", "recognition", "privacy", "clip"] as const;
export interface CatalogEntry {
  id: (typeof ids)[number];
  name: string;
  status: "missing" | "partial" | "unreadable" | "invalid" | "verified";
  installed: boolean;
  enabled: boolean;
  available: boolean;
  sizeBytes: number;
  sha256: string;
  manifestSha256?: string;
  version: string;
  source: string;
  license: string | null;
  runtime: string;
  cpuThreads: number;
  memoryMiB: number;
  downloading: boolean;
  offset: number;
}
interface Catalog {
  models: CatalogEntry[];
  paused: boolean;
  schemaVersion: number;
}
export function readCatalog(data: string): Catalog {
  const value = JSON.parse(data) as Catalog;
  if (
    value.schemaVersion !== 1 ||
    typeof value.paused !== "boolean" ||
    !Array.isArray(value.models) ||
    !ids.every((id) => value.models.some((item) => item.id === id)) ||
    value.models.length !== ids.length ||
    value.models.some(
      (item) =>
        !["missing", "partial", "unreadable", "invalid", "verified"].includes(item.status) ||
        item.installed !== (item.status === "verified") ||
        typeof item.available !== "boolean" ||
        (item.available && !item.installed) ||
        typeof item.enabled !== "boolean" ||
        typeof item.downloading !== "boolean" ||
        !Number.isSafeInteger(item.sizeBytes) ||
        item.sizeBytes <= 0 ||
        !Number.isSafeInteger(item.offset) ||
        item.offset < 0 ||
        item.offset > item.sizeBytes ||
        !/^[a-f0-9]{64}$/.test(item.sha256),
    )
  )
    throw new Error("Invalid model catalog");
  return value;
}
