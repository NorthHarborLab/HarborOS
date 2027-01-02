export type SnippetKind = "code" | "api";

export interface SnippetItem {
  id: string;
  title: string;
  kind: SnippetKind;
  content: string;
  createdAt: string;
}

export interface ImportedSnippetDraft {
  filePath: string;
  title: string;
  content: string;
}

export function canSaveSnippet(title: string, content: string): boolean {
  const trimmedTitle = title.trim();
  const trimmedContent = content.trim();
  return (
    trimmedTitle.length > 0 &&
    trimmedTitle.length <= 120 &&
    trimmedContent.length > 0 &&
    content.length <= 65536
  );
}

export function filterSnippets(
  items: readonly SnippetItem[],
  keyword: string,
): SnippetItem[] {
  const query = keyword.trim().toLowerCase();
  if (!query) {
    return [...items];
  }
  return items.filter(
    (item) =>
      item.title.toLowerCase().includes(query) ||
      item.kind.toLowerCase().includes(query) ||
      item.content.toLowerCase().includes(query),
  );
}

export function parseImportedFileDraft(
  params?: Record<string, unknown> | null,
): ImportedSnippetDraft | null {
  if (!params || params.intent !== "open-in-devkit" || typeof params.filePath !== "string") {
    return null;
  }
  const filePath = params.filePath.trim();
  if (!filePath) {
    return null;
  }
  const baseName = filePath.split("/").filter(Boolean).pop() || "Imported Snippet";
  return {
    filePath,
    title: baseName.slice(0, 120),
    content: `// Imported from MistyBerry File: ${filePath}\n`,
  };
}
