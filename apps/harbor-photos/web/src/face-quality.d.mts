export function needsReview(
  detection: { box: { x: number; y: number; width: number; height: number }; score: number },
  pixels: Uint8ClampedArray | Uint8Array,
  width: number,
  height: number,
  channels: 3 | 4,
): boolean;
export function describeFace(
  face: {
    detection: { box: { x: number; y: number; width: number; height: number }; score: number };
    descriptor: Float32Array;
    landmarks: { positions: { x: number; y: number }[] };
  },
  pixels: Uint8ClampedArray | Uint8Array,
  width: number,
  height: number,
  channels: 3 | 4,
): { descriptor: number[]; review: boolean; quality: number; crop: number[] }[];
