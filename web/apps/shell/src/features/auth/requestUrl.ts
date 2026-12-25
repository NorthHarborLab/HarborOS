export type RequestQueryValue =
  | string
  | number
  | boolean
  | null
  | undefined
  | readonly (string | number | boolean | null | undefined)[];

/** Builds a request URL from explicitly selected business query fields. */
export function requestUrl(path: string, query?: object): string {
  if (!query) return path;
  const values = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (Array.isArray(value)) {
      for (const item of value)
        if (item !== undefined && item !== null) values.append(key, String(item));
    } else if (value !== undefined && value !== null) values.set(key, String(value));
  }
  const suffix = values.toString();
  return suffix ? `${path}?${suffix}` : path;
}
