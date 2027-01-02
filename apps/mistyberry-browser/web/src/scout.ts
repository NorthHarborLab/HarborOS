import type { BrowserSession } from "./types";

export interface ScoutEvidence {
  time: number;
  digest: string;
  excerpt: string;
}

export interface ScoutSource {
  id: string;
  url: string;
  kind: "api" | "feed" | "page";
  intervalMinutes: number;
  remaining: number;
  expiresAt: number;
  nextAt: number;
  first?: ScoutEvidence | null;
  latest?: ScoutEvidence | null;
}

export interface ScoutShare {
  id: string;
  kind: "text" | "link" | "image";
  time: number;
  text: string;
  image?: string | null;
}

export interface ScoutState {
  journal: { sources: ScoutSource[]; inbox: ScoutShare[] };
  session?: BrowserSession | null;
}

export type ScoutCommand =
  | {
      action: "allow";
      url: string;
      kind: ScoutSource["kind"];
      intervalMinutes: number;
      budget: number;
    }
  | { action: "read" | "verify" | "revoke" | "open" | "forget"; id: string }
  | { action: "collect"; id: string; sessionId: string }
  | { action: "share"; kind: ScoutShare["kind"]; text: string; image?: string };

export function reviewStatus(source: ScoutSource) {
  if (!source.first || !source.latest) return "scoutBaseline";
  return source.first.digest === source.latest.digest ? "scoutMatching" : "scoutConflict";
}

// Decode only the file chosen in this form. Redrawing strips file metadata and limits upload size.
export async function prepareScreenshot(file: File): Promise<string> {
  if (!["image/jpeg", "image/png", "image/webp"].includes(file.type) || file.size > 8 * 1024 * 1024)
    throw new Error("unsupported_image");
  const image = await createImageBitmap(file);
  try {
    const scale = Math.min(1, 1600 / Math.max(image.width, image.height));
    const canvas = document.createElement("canvas");
    canvas.width = Math.max(1, Math.round(image.width * scale));
    canvas.height = Math.max(1, Math.round(image.height * scale));
    const ctx = canvas.getContext("2d");
    if (!ctx) throw new Error("no_canvas");
    ctx.fillStyle = "white";
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    ctx.drawImage(image, 0, 0, canvas.width, canvas.height);
    for (const quality of [0.85, 0.65, 0.45]) {
      const data = canvas.toDataURL("image/jpeg", quality).split(",")[1];
      if (data && data.length <= 699048) return data;
    }
    throw new Error("image_too_large");
  } finally {
    image.close();
  }
}
