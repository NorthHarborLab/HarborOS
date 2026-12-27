export function canSaveSnippet(title: string, content: string) {
  return title.trim().length > 0 && content.trim().length > 0;
}
