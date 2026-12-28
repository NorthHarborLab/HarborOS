export interface Review {
  action: "move" | "trash" | "restore";
  provider: string;
  library: string;
  files: { source: string; key: string }[];
}

// Reject unsolicited paths, confirmation state and writer options. Files reconstructs
// the review from the current user's library and a limited list of version keys.
export function parseReview(input: unknown): Review | null {
  if (!input || typeof input !== "object") return null;
  const { action, provider, library, files } = input as Record<string, unknown>;
  if (action !== "move" && action !== "trash" && action !== "restore") return null;
  const name = /^[a-z0-9-]{1,64}$/;
  if (
    typeof provider !== "string" ||
    !name.test(provider) ||
    typeof library !== "string" ||
    !name.test(library) ||
    !Array.isArray(files) ||
    files.length > 100
  )
    return null;
  if ((action === "restore") !== !files.length) return null;
  const items: Review["files"] = [];
  for (const item of files) {
    if (!item || typeof item !== "object") return null;
    const { source, key } = item as Record<string, unknown>;
    if (
      typeof source !== "string" ||
      !/^[0-9a-f]{32}$/.test(source) ||
      typeof key !== "string" ||
      !/^[0-9a-f]{64}$/.test(key)
    )
      return null;
    items.push({ source, key });
  }
  return { action, provider, library, files: items };
}
