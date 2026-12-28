import type { Asset } from "./library";

export type MotionFile = Pick<Asset, "source" | "path" | "size" | "key">;
export const supportsMotion = (path: string) => /\.(jpe?g|heic|heif|avif)$/i.test(path);
export const animation = (path: string) => /\.(gif|apng)$/i.test(path);

// Only match an exact, same-source filename stem; suffixes are case-insensitive.
export function findCompanion(still: MotionFile, items: readonly MotionFile[]) {
  if (!supportsMotion(still.path)) return;
  const stem = still.path.slice(0, still.path.lastIndexOf("."));
  const matches = items.filter(
    (item) =>
      item.source === still.source &&
      item.path.startsWith(stem) &&
      /^\.(mov|mp4)$/i.test(item.path.slice(stem.length)),
  );
  if (matches.length === 1) return matches[0];
}

// Decode the motion payload only when the user has explicitly opened the JPEG original.
export async function embeddedClip(blob: Blob): Promise<Blob | undefined> {
  if (blob.size < 32) return;
  const prefix = new Uint8Array(await blob.slice(0, 512 * 1024).arrayBuffer());
  if (prefix[0] !== 255 || prefix[1] !== 216) return;
  const xmp = new TextDecoder().decode(prefix);
  const oldOffset = /\bMicroVideoOffset\s*=\s*["']([0-9]{1,10})["']/.exec(xmp)?.[1];
  let size = Number(oldOffset);
  if (!size) {
    if (!xmp.includes("MotionPhoto")) return;
    for (const entry of xmp.matchAll(/<Container:Item\b[^>]{1,1024}>/g)) {
      if (
        !/\bItem:Mime\s*=\s*["']video\/mp4["']/.test(entry[0]) ||
        !/\bItem:Semantic\s*=\s*["']MotionPhoto["']/.test(entry[0])
      )
        continue;
      size = Number(/\bItem:Length\s*=\s*["']([0-9]{1,10})["']/.exec(entry[0])?.[1]);
      break;
    }
  }
  if (!Number.isSafeInteger(size) || size < 16 || size >= blob.size) return;
  const start = blob.size - size;
  const header = new DataView(await blob.slice(start, start + 8).arrayBuffer());
  if (header.getUint32(4) !== 0x66747970 || header.getUint32(0) < 16 || header.getUint32(0) > size)
    return;
  return blob.slice(start, blob.size, "video/mp4");
}
