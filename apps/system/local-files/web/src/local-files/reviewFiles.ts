export interface Review {
  action: "move" | "trash" | "restore";
  provider: string;
  library: string;
  files: { source: string; key: string }[];
  recovery?: { operationId: string; paths: string[]; destination: string };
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

// Only the authenticated Files recovery endpoint is allowed to populate this field.
export function parseRecovery(input: unknown): Review | null {
  const selection = parseReview(input);
  if (!selection || selection.action === "restore") return null;
  const { operationId, confirmedPaths, destination } = input as Record<string, unknown>;
  if (
    typeof operationId !== "string" ||
    !/^[0-9a-f]{32}$/.test(operationId) ||
    !Array.isArray(confirmedPaths) ||
    confirmedPaths.length !== selection.files.length ||
    !confirmedPaths.every((path) => typeof path === "string" && path.startsWith("/")) ||
    (selection.action === "move" &&
      (typeof destination !== "string" || !destination.startsWith("/")))
  )
    return null;
  return {
    ...selection,
    recovery: {
      operationId,
      paths: confirmedPaths,
      destination: typeof destination === "string" ? destination : "",
    },
  };
}
