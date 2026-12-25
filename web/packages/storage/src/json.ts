import { StorageError } from "./errors";

export function snapshotJson(value: unknown): unknown {
  return visit(value, new WeakSet<object>());
}

export function serializeJson(value: unknown): string {
  return JSON.stringify(snapshotJson(value));
}

function visit(value: unknown, ancestors: WeakSet<object>): unknown {
  if (value === null || typeof value === "string" || typeof value === "boolean") return value;
  if (typeof value === "number") {
    if (Number.isFinite(value)) return value;
    throw invalid("JSON numbers must be finite");
  }
  if (typeof value !== "object") throw invalid(`Unsupported JSON value: ${typeof value}`);
  if (ancestors.has(value)) throw invalid("JSON value must not contain cycles");
  const prototype = Object.getPrototypeOf(value) as unknown;
  if (!Array.isArray(value) && prototype !== Object.prototype && prototype !== null)
    throw invalid("JSON objects must be plain objects");
  if (Reflect.ownKeys(value).some((key) => typeof key === "symbol"))
    throw invalid("JSON objects must not contain symbol keys");
  ancestors.add(value);
  try {
    if (Array.isArray(value)) return value.map((item) => visit(item, ancestors));
    return Object.fromEntries(
      Object.entries(value).map(([key, item]) => [key, visit(item, ancestors)]),
    );
  } finally {
    ancestors.delete(value);
  }
}

function invalid(message: string): StorageError {
  return new StorageError("INVALID_ARGUMENT", message);
}
