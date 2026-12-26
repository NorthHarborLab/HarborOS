/** Creates a JSON-wire-safe DTO without retaining Vue reactive proxies. */
export function plainDto<T>(value: T): T {
  if (value === undefined) return value;
  return JSON.parse(JSON.stringify(value)) as T;
}
