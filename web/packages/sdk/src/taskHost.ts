import type {
  DesktopTaskCompletion,
  DesktopTaskCreateInput,
  DesktopTaskListOptions,
  DesktopTaskMethod,
  DesktopTasks,
  DesktopTaskUpdateInput,
} from "@desktop/contracts";

const MAX_RESULT_BYTES = 16 * 1024 * 1024;

export function dispatchTasks(
  method: DesktopTaskMethod,
  raw: unknown,
  tasks: DesktopTasks | undefined,
): Promise<unknown> {
  if (!tasks) throw unsupported();
  const params = record(raw);
  switch (method) {
    case "tasks.create":
      exact(params, ["input"]);
      return tasks.create(createInput(params.input));
    case "tasks.update":
      exact(params, ["id", "input"]);
      return tasks.update(id(params.id), updateInput(params.input));
    case "tasks.complete":
      exact(params, ["id", "completion"]);
      return tasks.complete(id(params.id), completion(params.completion));
    case "tasks.fail":
      exact(params, ["id", "error", "retryable"]);
      return tasks.fail(
        id(params.id),
        text(params.error, "error", 2_000),
        optionalBoolean(params.retryable, "retryable"),
      );
    case "tasks.list":
      exact(params, ["options"]);
      return tasks.list(listOptions(params.options));
    case "tasks.open":
      exact(params, ["id"]);
      return tasks.open(id(params.id));
    default:
      throw invalid("Unknown task method");
  }
}

function createInput(value: unknown): DesktopTaskCreateInput {
  const input = record(value);
  exact(input, ["title", "detail", "retryable", "cancellable"]);
  return {
    title: text(input.title, "title", 160),
    ...(input.detail === undefined ? {} : { detail: text(input.detail, "detail", 1_000) }),
    ...(input.cancellable === undefined
      ? {}
      : { cancellable: optionalBoolean(input.cancellable, "cancellable") }),
    ...(input.retryable === undefined
      ? {}
      : { retryable: optionalBoolean(input.retryable, "retryable") }),
  };
}

function updateInput(value: unknown): DesktopTaskUpdateInput {
  const input = record(value);
  exact(input, ["title", "detail", "progress"]);
  if (!Object.keys(input).length) throw invalid("Task update must contain a field");
  return {
    ...(input.title === undefined ? {} : { title: text(input.title, "title", 160) }),
    ...(input.detail === undefined
      ? {}
      : { detail: input.detail === null ? null : text(input.detail, "detail", 1_000) }),
    ...(input.progress === undefined ? {} : { progress: progress(input.progress) }),
  };
}

function completion(value: unknown): DesktopTaskCompletion | undefined {
  if (value === undefined) return undefined;
  const input = record(value);
  exact(input, ["fileName", "mediaType", "bytes", "size", "unavailableReason"]);
  const bytes = input.bytes;
  if (bytes !== undefined && !(bytes instanceof Uint8Array))
    throw invalid("bytes must be a Uint8Array");
  if (bytes && bytes.byteLength > MAX_RESULT_BYTES)
    throw invalid("Task result exceeds the 16 MiB transfer limit");
  if (bytes && input.fileName === undefined) throw invalid("fileName is required for task bytes");
  if (
    input.size !== undefined &&
    (!Number.isSafeInteger(input.size) ||
      Number(input.size) < 0 ||
      Number(input.size) > 1_000_000_000)
  )
    throw invalid("size must be between 0 and 1000000000");
  if (bytes && input.size !== undefined && Number(input.size) !== bytes.byteLength)
    throw invalid("size does not match task bytes");
  if (!bytes && input.fileName !== undefined && input.size === undefined)
    throw invalid("size is required for an unavailable task result");
  if (!bytes && input.fileName !== undefined && input.unavailableReason === undefined)
    throw invalid("unavailableReason is required for an unavailable task result");
  if (input.unavailableReason !== undefined && input.fileName === undefined)
    throw invalid("fileName is required with unavailableReason");
  return {
    ...(input.fileName === undefined ? {} : { fileName: fileName(input.fileName) }),
    ...(input.mediaType === undefined ? {} : { mediaType: mediaType(input.mediaType) }),
    ...(bytes === undefined ? {} : { bytes }),
    ...(input.size === undefined ? {} : { size: Number(input.size) }),
    ...(input.unavailableReason === undefined
      ? {}
      : { unavailableReason: text(input.unavailableReason, "unavailableReason", 500) }),
  };
}

function listOptions(value: unknown): DesktopTaskListOptions | undefined {
  if (value === undefined) return undefined;
  const input = record(value);
  exact(input, ["cursor", "limit", "status"]);
  if (input.cursor !== undefined && typeof input.cursor !== "string")
    throw invalid("cursor must be a string");
  if (
    input.limit !== undefined &&
    (!Number.isSafeInteger(input.limit) || Number(input.limit) < 1 || Number(input.limit) > 100)
  )
    throw invalid("limit must be between 1 and 100");
  const statuses = ["running", "completed", "failed", "interrupted"];
  if (input.status !== undefined && !statuses.includes(String(input.status)))
    throw invalid("Invalid task status");
  return input as DesktopTaskListOptions;
}

function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw invalid("params must be an object");
  return value as Record<string, unknown>;
}

function exact(value: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(value).some((key) => !allowed.includes(key)))
    throw invalid("Task request contains unsupported fields");
}

function id(value: unknown): string {
  const result = text(value, "id", 100);
  if (!/^[A-Za-z0-9_-]+$/.test(result)) throw invalid("Invalid task id");
  return result;
}

function text(value: unknown, name: string, maximum: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > maximum)
    throw invalid(`${name} must contain 1 to ${maximum} characters`);
  return value.trim();
}

function fileName(value: unknown): string {
  const result = text(value, "fileName", 180);
  if (
    result.includes("\\") ||
    result.includes("/") ||
    [...result].some((character) => character.charCodeAt(0) < 32) ||
    result === "." ||
    result === ".."
  )
    throw invalid("Invalid result file name");
  return result;
}

function mediaType(value: unknown): string {
  const result = text(value, "mediaType", 120).toLowerCase();
  if (!/^[a-z0-9!#$&^_.+-]+\/[a-z0-9!#$&^_.+-]+$/.test(result))
    throw invalid("Invalid result media type");
  return result;
}

function progress(value: unknown): number | null {
  if (value === null) return null;
  if (typeof value !== "number" || !Number.isFinite(value) || value < 0 || value > 100)
    throw invalid("progress must be null or a number between 0 and 100");
  return value;
}

function optionalBoolean(value: unknown, name: string): boolean | undefined {
  if (value === undefined) return undefined;
  if (typeof value !== "boolean") throw invalid(`${name} must be a boolean`);
  return value;
}

function invalid(message: string): Error {
  return Object.assign(new Error(message), { code: "INVALID_ARGUMENT", status: 400 });
}

function unsupported(): Error {
  return Object.assign(new Error("Desktop task capability is unavailable"), {
    code: "NOT_SUPPORTED",
  });
}
