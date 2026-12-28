export function needsReview(
  detection: { box: { x: number; y: number; width: number; height: number }; score: number },
  pixels: Uint8ClampedArray | Uint8Array,
  width: number,
  height: number,
  channels: 3 | 4,
): boolean;
