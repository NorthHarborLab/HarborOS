export const emptyFilter = () => ({ minPixels: 0, maxPixels: 0, minKiB: 0, maxKiB: 0 });
export type DisplayFilter = ReturnType<typeof emptyFilter>;

export const hasLimits = (filter: DisplayFilter) => Object.values(filter).some(Boolean);

export function validLimits(filter: DisplayFilter) {
  return (
    Object.values(filter).every((v) => Number.isInteger(v) && v >= 0 && v <= 2147483647) &&
    (!filter.maxPixels || filter.maxPixels >= filter.minPixels) &&
    (!filter.maxKiB || filter.maxKiB >= filter.minKiB)
  );
}

// 仅在已获准返回的当前结果中计数。两个规则分别命中时，总过滤数只增加一次。
export function screenMedia<T extends { size: number; pixels?: number | null }>(
  candidates: T[],
  rule: DisplayFilter,
) {
  let sizeHits = 0,
    pixelHits = 0,
    unknown = 0;
  const items = candidates.filter(({ size, pixels }) => {
    const bySize = size < rule.minKiB * 1024 || (rule.maxKiB > 0 && size > rule.maxKiB * 1024);
    const byPixels =
      pixels != null &&
      pixels > 0 &&
      (pixels < rule.minPixels || (rule.maxPixels > 0 && pixels > rule.maxPixels));
    if (bySize) sizeHits++;
    if (byPixels) pixelHits++;
    if (pixels == null || pixels <= 0) unknown++;
    return !bySize && !byPixels;
  });
  return { items, hidden: candidates.length - items.length, sizeHits, pixelHits, unknown };
}
