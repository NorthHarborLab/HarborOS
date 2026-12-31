import type { MindMemoryItemDto as Memory } from "./types";

export function validProject(value: string): boolean {
  return /^[\p{L}\p{Nd}_.-]{0,64}$/u.test(value.trim());
}

export function projectMemories(items: Memory[], project: string, query = "", now = Date.now()) {
  const term = query.trim().toLowerCase();
  return items
    .filter(
      (m) =>
        (m.projectId ?? "") === project &&
        (m.expiresAtMs == null || m.expiresAtMs > now) &&
        (!term || m.title.toLowerCase().includes(term) || m.content.toLowerCase().includes(term)),
    )
    .sort((a, b) => Number(b.status === "pending") - Number(a.status === "pending"));
}

export function memoryDraft(projectId: string, item?: Memory) {
  return {
    projectId,
    memoryId: item?.memoryId,
    expectedVersion: item?.version,
    kind: item?.kind ?? "preference",
    purpose: item?.purpose ?? "chat",
    title: item?.title ?? "",
    content: item?.content ?? "",
    sensitivity: item?.sensitivity ?? "normal",
    locked: item?.locked ?? true,
    relatedIds: [...(item?.relatedIds ?? [])],
    ttlHours: "" as number | "",
  };
}

export function linkTargets(items: Memory[], draft: ReturnType<typeof memoryDraft>) {
  return projectMemories(items, draft.projectId).filter(
    (m) =>
      m.memoryId !== draft.memoryId &&
      m.status === "active" &&
      m.purpose === draft.purpose &&
      m.sensitivity === draft.sensitivity,
  );
}

export function memoryWrite(
  draft: ReturnType<typeof memoryDraft>,
  action: "upsert" | "correct" | "confirm",
) {
  const { ttlHours, ...input } = draft;
  return {
    ...input,
    action,
    title: input.title.trim(),
    content: input.content.trim(),
    ttlHours: ttlHours === "" ? undefined : ttlHours,
  };
}
