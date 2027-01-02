import type { DesktopDevKnowledgeItem, DesktopDevKnowledgeSelection } from "@mistyberry/desktop-sdk";

export interface DraftKnowledge {
  selection: DesktopDevKnowledgeSelection;
  items: DesktopDevKnowledgeItem[];
}

export function knowledgeSize(items: DesktopDevKnowledgeItem[] = []) {
  return items.reduce((total, item) => total + item.title.length + item.text.length, 0);
}

export function findKnowledge(items: DesktopDevKnowledgeItem[], query: string, kind: string) {
  const terms = Array.from(new Set(query.trim().toLowerCase().split(/\s+/).filter(Boolean)));
  return items
    .filter((item) => !kind || item.kind === kind)
    .map((item) => {
      const title = item.title.toLowerCase();
      const text = item.text.toLowerCase();
      return {
        item,
        score: terms.reduce(
          (sum, term) => sum + (title.includes(term) ? 2 : text.includes(term) ? 1 : 0),
          0,
        ),
      };
    })
    .filter((row) => !terms.length || row.score)
    .sort((a, b) => b.score - a.score || Number(b.item.pinned) - Number(a.item.pinned))
    .map((row) => row.item);
}

export function selectionIssue(items: DesktopDevKnowledgeItem[], other: number) {
  if (items.length > 16) return "每轮最多选择 16 条知识";
  if (knowledgeSize(items) + other > 32000) return "知识与其他引用合计超过 32000 字符";
  return "";
}

export type KnowledgeDecision = Omit<DesktopDevKnowledgeSelection, "engine">;
export function findRequestedKnowledge(items: DesktopDevKnowledgeItem[], query: string) {
  const needle = query.toUpperCase();
  return !needle.trim()
    ? []
    : items.filter(
        (item) =>
          item.title.toUpperCase().includes(needle) || item.text.toUpperCase().includes(needle),
      );
}
export function knowledgeDecision(
  snapshot: { projectId: string; revision: number; items: DesktopDevKnowledgeItem[] },
  query: string,
  model: string,
  ids: string[],
): KnowledgeDecision | undefined {
  if (
    !query.trim() ||
    !/^[A-F0-9]{64}$/u.test(model) ||
    ids.length > 4 ||
    new Set(ids).size !== ids.length
  )
    return;
  const selected = findRequestedKnowledge(snapshot.items, query).filter((item) =>
    ids.includes(item.id),
  );
  if (selected.length !== ids.length || knowledgeSize(selected) > 8000) return;
  return {
    projectId: snapshot.projectId,
    revision: snapshot.revision,
    model,
    ids: selected.map((item) => item.id),
  };
}
