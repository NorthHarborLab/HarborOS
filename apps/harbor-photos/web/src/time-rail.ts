export const keyLength = { day: 10, month: 7, year: 4 };

export interface TimeGroup {
  /** Library-local YYYY-MM-DD, YYYY-MM or YYYY, in display order. */
  key: string;
  title: string;
  top: number;
}

export interface ScrollMetrics {
  top: number;
  range: number;
  viewport: number;
  /** Distance from the start of the scroll container to the first unoccluded row. */
  inset: number;
}

// Reserve room for centered year labels and the date preview at either end.
export const railInset = 16;
export function railPoint(y: number, travel: number, labels: ReturnType<typeof timeMarks>) {
  const offset = y - railInset;
  const hit = labels.find((mark) => Math.abs(mark.position * travel - offset) <= 12);
  if (hit) return { position: hit.position, date: hit.index };
  return { position: Math.min(1, Math.max(0, offset / travel)) };
}

// Each date covers its actual virtual rows, including large same-day imports.
export function sectionAt(dates: TimeGroup[], offset: number) {
  let lo = 0;
  let hi = dates.length;
  while (lo + 1 < hi) {
    const mid = (lo + hi) >> 1;
    if (dates[mid]!.top <= offset) lo = mid;
    else hi = mid;
  }
  return lo;
}

export function keyOffset(key: string, dates: TimeGroup[], y: number, page: number, span: number) {
  const index = sectionAt(dates, y + 0.5);
  switch (key) {
    case "ArrowUp":
    case "ArrowLeft":
      return Math.max(y - page, dates[index - 1]?.top ?? 0);
    case "ArrowDown":
    case "ArrowRight":
      return Math.min(y + page, dates[index + 1]?.top ?? span);
    case "PageUp":
      return Math.max(0, y - page);
    case "PageDown":
      return Math.min(y + page, span);
    case "Home":
      return 0;
    case "End":
      return span;
  }
}

export function timeMarks(dates: TimeGroup[], span: number, height: number, inset = 0) {
  const marks: { index: number; position: number; year: string }[] = [];
  let lastLabel = -Infinity;
  let lastYear = "";
  for (const [index, date] of dates.entries()) {
    const year = date.key.slice(0, 4);
    if (year === lastYear) continue;
    lastYear = year;
    const position = index === 0 ? 0 : Math.min(1, Math.max(0, (date.top + inset) / span));
    const pixel = height * position;
    if (pixel - lastLabel < 32) continue;
    lastLabel = pixel;
    marks.push({ index, position, year });
  }
  return marks;
}

// The gallery cursor always pages newest first, including in oldest-first albums.
// A filtered-out page can end partway through the requested date.
export function dateTarget(
  dates: TimeGroup[],
  target: string,
  oldestLoaded: string,
  cursor: string | null,
  requested: ReadonlySet<string>,
) {
  const found = dates.find((date) => date.key === target);
  if (found) return found.top;
  if (!cursor || target > oldestLoaded.slice(0, target.length)) return "missing";
  return requested.has(cursor) ? "stalled" : "next";
}
