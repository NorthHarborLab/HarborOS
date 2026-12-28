export type FaceBox = [number, number, number, number];

export interface FaceMark {
  id: string;
  name: string | null;
  crop: FaceBox;
  face?: string;
  detector?: string;
  alias?: string | null;
  cover?: number;
  confirmed?: number;
  publication?: "person" | "single" | "review" | "ignored" | "hidden";
  quality?: number;
  hidden?: number;
  ignored?: number;
  suggestion?: string | null;
}

export function frame([x, y, w, h]: FaceBox) {
  return { left: x * 100 + "%", top: y * 100 + "%", width: w * 100 + "%", height: h * 100 + "%" };
}

export function rectangle(x0: number, y0: number, x1: number, y1: number): FaceBox {
  const clamp = (v: number) => Math.max(0, Math.min(1, v));
  const x = clamp(Math.min(x0, x1)),
    y = clamp(Math.min(y0, y1));
  return [x, y, clamp(Math.max(x0, x1)) - x, clamp(Math.max(y0, y1)) - y];
}

export function markMatches(mark: FaceMark, section: string) {
  if (mark.hidden) return section === "hidden";
  if (mark.ignored) return section === "ignored";
  if (mark.publication === "review" || mark.suggestion) return section === "pending";
  if (mark.publication === "single") return section === "single";
  if (section === "unnamed") return !mark.name;
  if (section === "pending") return !mark.publication && !mark.confirmed;
  return section === "all";
}
