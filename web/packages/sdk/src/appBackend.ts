import type {
  DesktopAppBackend,
  DesktopAppBackendBytesOptions,
  DesktopAppBackendClientResponse,
  DesktopAppBackendJsonOptions,
  DesktopAppBackendRequest,
  DesktopAppBackendResponse,
  DesktopAppBackendSseOptions,
  DesktopAppBackendStreamTicketRequest,
  DesktopAppBackendStreamTicketResponse,
  DesktopAppBackendWireRequest,
  DesktopMethod,
  DesktopSseMessage,
} from "@desktop/contracts";

export interface MistyBerryBackendErrorInit {
  status: number;
  code: string;
  message: string;
  headers?: Record<string, string>;
  bodyText?: string;
  details?: unknown;
}

/** 表示应用后端返回的非 2xx HTTP 错误，自动提取结构化 { code, message } 与 HTTP 状态码。 */
export class MistyBerryBackendError extends Error {
  override readonly name = "MistyBerryBackendError";
  readonly status: number;
  readonly code: string;
  readonly headers: Record<string, string>;
  readonly bodyText: string;
  readonly details?: unknown;

  constructor(init: MistyBerryBackendErrorInit) {
    super(init.message);
    Object.setPrototypeOf(this, new.target.prototype);
    this.status = init.status;
    this.code = init.code;
    this.headers = init.headers ?? {};
    this.bodyText = init.bodyText ?? "";
    this.details = init.details;
  }

  static fromResponse(
    response: Pick<DesktopAppBackendResponse, "status" | "headers" | "bodyText" | "bodyBytes">,
    fallbackCode?: string,
  ): MistyBerryBackendError {
    const defaultCode = fallbackCode ?? `HTTP_${response.status}`;
    const rawText =
      response.bodyText ||
      (response.bodyBytes && response.bodyBytes.byteLength > 0
        ? new TextDecoder().decode(response.bodyBytes)
        : "");
    const trimmed = rawText.trim();
    if (trimmed) {
      try {
        const parsed: unknown = JSON.parse(trimmed);
        if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
          const record = parsed as Record<string, unknown>;
          const nested =
            record.error && typeof record.error === "object" && !Array.isArray(record.error)
              ? (record.error as Record<string, unknown>)
              : undefined;
          const code =
            (typeof record.code === "string" && record.code.trim()) ||
            (typeof nested?.code === "string" && nested.code.trim()) ||
            defaultCode;
          const message =
            (typeof record.message === "string" && record.message.trim()) ||
            (typeof nested?.message === "string" && nested.message.trim()) ||
            (typeof record.detail === "string" && record.detail.trim()) ||
            (typeof record.title === "string" && record.title.trim()) ||
            `Backend request failed with status ${response.status}`;
          return new MistyBerryBackendError({
            status: response.status,
            code,
            message,
            headers: response.headers,
            bodyText: rawText,
            details: record.details !== undefined ? record.details : parsed,
          });
        }
      } catch {
        // Non-JSON error body falls back to plain text summary below.
      }
    }
    return new MistyBerryBackendError({
      status: response.status,
      code: defaultCode,
      message: trimmed || `Backend request failed with status ${response.status}`,
      headers: response.headers,
      bodyText: rawText,
    });
  }
}

export function isMistyBerryBackendError(error: unknown): error is MistyBerryBackendError {
  return error instanceof MistyBerryBackendError;
}

function createAbortError(reason?: unknown): Error {
  if (reason instanceof Error) return reason;
  if (typeof DOMException !== "undefined") {
    return new DOMException(
      typeof reason === "string" && reason ? reason : "The operation was aborted.",
      "AbortError",
    );
  }
  return Object.assign(
    new Error(typeof reason === "string" && reason ? reason : "The operation was aborted."),
    { name: "AbortError", code: "ABORT_ERR" },
  );
}

function withAbortSignal<T>(promise: Promise<T>, signal?: AbortSignal): Promise<T> {
  if (!signal) return promise;
  if (signal.aborted) return Promise.reject(createAbortError(signal.reason));
  return new Promise<T>((resolve, reject) => {
    const onAbort = () => {
      reject(createAbortError(signal.reason));
    };
    signal.addEventListener("abort", onAbort, { once: true });
    promise.then(
      (value) => {
        signal.removeEventListener("abort", onAbort);
        resolve(value);
      },
      (error) => {
        signal.removeEventListener("abort", onAbort);
        reject(error);
      },
    );
  });
}

function ensureSuccess(response: DesktopAppBackendClientResponse): DesktopAppBackendClientResponse {
  if (response.status < 200 || response.status >= 300) {
    throw MistyBerryBackendError.fromResponse(response);
  }
  return response;
}

function parseJsonResponse<T>(response: DesktopAppBackendClientResponse): T {
  ensureSuccess(response);
  if (response.status === 204 || !response.bodyText.trim()) {
    return undefined as T;
  }
  return response.json<T>();
}

function mergeJsonHeaders(headers?: Record<string, string>): Record<string, string> | undefined {
  if (!headers) return { Accept: "application/json" };
  const hasAccept = Object.keys(headers).some((key) => key.toLowerCase() === "accept");
  return hasAccept ? { ...headers } : { Accept: "application/json", ...headers };
}

function buildDirectFetchBody(
  body: unknown,
  method: string,
  headers: Headers,
): BodyInit | undefined {
  if (body === undefined || method === "GET" || method === "HEAD") return undefined;
  if (typeof body === "string") return body;
  if (body instanceof ArrayBuffer) {
    if (!headers.has("Content-Type")) headers.set("Content-Type", "application/octet-stream");
    return body;
  }
  if (ArrayBuffer.isView(body)) {
    if (!headers.has("Content-Type")) headers.set("Content-Type", "application/octet-stream");
    const copy = new Uint8Array(body.byteLength);
    copy.set(new Uint8Array(body.buffer, body.byteOffset, body.byteLength));
    return copy;
  }
  if (typeof Blob !== "undefined" && body instanceof Blob) return body;
  if (!headers.has("Content-Type")) headers.set("Content-Type", "application/json");
  return JSON.stringify(body);
}

/** 按 WHATWG Server-Sent Events 规范从 ReadableStream 逐帧解析事件流。 */
export async function* parseSseStream<T = string>(
  stream: ReadableStream<Uint8Array>,
  options?: Pick<DesktopAppBackendSseOptions<T>, "parseJson" | "parse" | "signal">,
): AsyncGenerator<DesktopSseMessage<T>, void, void> {
  const reader = stream.getReader();
  const decoder = new TextDecoder("utf-8");
  let buffer = "";
  let eventName = "";
  let dataLines: string[] = [];
  let frameId: string | undefined;
  let retryMs: number | undefined;
  let sawCr = false;

  const flushFrame = (): DesktopSseMessage<T> | undefined => {
    if (dataLines.length === 0) {
      eventName = "";
      retryMs = undefined;
      return undefined;
    }
    const rawData = dataLines.join("\n");
    const event = eventName || "message";
    const data: T = options?.parse
      ? options.parse(rawData, event)
      : options?.parseJson
        ? (JSON.parse(rawData) as T)
        : (rawData as unknown as T);
    const frame: DesktopSseMessage<T> = {
      event,
      data,
      rawData,
      ...(frameId !== undefined ? { id: frameId } : {}),
      ...(retryMs !== undefined ? { retry: retryMs } : {}),
    };
    eventName = "";
    dataLines = [];
    retryMs = undefined;
    return frame;
  };

  const processLine = (line: string): DesktopSseMessage<T> | undefined => {
    if (line === "") return flushFrame();
    if (line.startsWith(":")) return undefined;
    const colon = line.indexOf(":");
    const field = colon === -1 ? line : line.slice(0, colon);
    let value = colon === -1 ? "" : line.slice(colon + 1);
    if (value.startsWith(" ")) value = value.slice(1);
    switch (field) {
      case "event":
        eventName = value;
        break;
      case "data":
        dataLines.push(value);
        break;
      case "id":
        if (!value.includes("\0")) frameId = value;
        break;
      case "retry":
        if (/^\d+$/.test(value)) retryMs = Number(value);
        break;
      default:
        break;
    }
    return undefined;
  };

  try {
    while (true) {
      if (options?.signal?.aborted) throw createAbortError(options.signal.reason);
      const { done, value } = await reader.read();
      const chunkText = done
        ? decoder.decode()
        : decoder.decode(value, { stream: true });
      if (chunkText) {
        let start = 0;
        if (sawCr) {
          sawCr = false;
          if (chunkText.startsWith("\n")) start = 1;
        }
        buffer += start > 0 ? chunkText.slice(start) : chunkText;
      }

      let cursor = 0;
      for (let i = 0; i < buffer.length; i += 1) {
        const ch = buffer[i];
        if (ch === "\r" || ch === "\n") {
          if (ch === "\r" && i === buffer.length - 1 && !done) {
            sawCr = true;
            const line = buffer.slice(cursor, i);
            cursor = buffer.length;
            const emitted = processLine(line);
            if (emitted) yield emitted;
            break;
          }
          const line = buffer.slice(cursor, i);
          if (ch === "\r" && buffer[i + 1] === "\n") i += 1;
          cursor = i + 1;
          const emitted = processLine(line);
          if (emitted) yield emitted;
        }
      }
      if (cursor > 0) buffer = buffer.slice(cursor);

      if (done) {
        if (buffer.length > 0) {
          const emitted = processLine(buffer);
          buffer = "";
          if (emitted) yield emitted;
        }
        const trailing = flushFrame();
        if (trailing) yield trailing;
        break;
      }
    }
  } finally {
    try {
      await reader.cancel();
    } catch {
      // Ignore stream cancel errors during cleanup.
    }
    reader.releaseLock();
  }
}

export function createAppBackendClient(
  call: <T>(method: DesktopMethod, params?: unknown, requestTimeout?: number) => Promise<T>,
  defaultTimeoutMs = 60_000,
): DesktopAppBackend {
  const createStreamTicket = (
    input: DesktopAppBackendStreamTicketRequest,
  ): Promise<DesktopAppBackendStreamTicketResponse> =>
    call("appBackend.createStreamTicket", input, defaultTimeoutMs);

  const request = async (
    input: DesktopAppBackendRequest,
  ): Promise<DesktopAppBackendClientResponse> => {
    if (input.signal?.aborted) {
      throw createAbortError(input.signal.reason);
    }
    const wireInput: DesktopAppBackendWireRequest = {
      path: input.path,
      ...(input.method !== undefined ? { method: input.method } : {}),
      ...(input.query !== undefined ? { query: input.query } : {}),
      ...(input.headers !== undefined ? { headers: input.headers } : {}),
      ...(input.body !== undefined ? { body: input.body } : {}),
      ...(input.timeoutMs !== undefined ? { timeoutMs: input.timeoutMs } : {}),
      ...(input.responseType !== undefined ? { responseType: input.responseType } : {}),
    };
    const effectiveTimeout =
      typeof input.timeoutMs === "number" && Number.isFinite(input.timeoutMs) && input.timeoutMs > 0
        ? input.timeoutMs
        : defaultTimeoutMs;
    const res = await withAbortSignal(
      call<DesktopAppBackendResponse>("appBackend.request", wireInput, effectiveTimeout),
      input.signal,
    );
    return {
      ...res,
      json<T = unknown>(): T {
        if (res.bodyText) return JSON.parse(res.bodyText) as T;
        if (res.bodyBytes) return JSON.parse(new TextDecoder().decode(res.bodyBytes)) as T;
        return JSON.parse(res.bodyText) as T;
      },
      bytes(): Uint8Array {
        if (res.bodyBytes instanceof Uint8Array) return res.bodyBytes;
        if (res.bodyBytes && ArrayBuffer.isView(res.bodyBytes)) {
          const view = res.bodyBytes as ArrayBufferView;
          return new Uint8Array(view.buffer, view.byteOffset, view.byteLength);
        }
        return new TextEncoder().encode(res.bodyText);
      },
    };
  };

  return {
    request,
    async requestBytes(
      pathOrInput: string | DesktopAppBackendRequest,
      options?: DesktopAppBackendBytesOptions,
    ): Promise<Uint8Array> {
      const normalized: DesktopAppBackendRequest =
        typeof pathOrInput === "string"
          ? {
              path: pathOrInput,
              method: options?.method ?? "GET",
              query: options?.query,
              headers: options?.headers,
              body: options?.body,
              timeoutMs: options?.timeoutMs,
              signal: options?.signal,
              responseType: "bytes",
            }
          : {
              ...pathOrInput,
              responseType: "bytes",
            };
      const res = await request(normalized);
      ensureSuccess(res);
      return res.bytes();
    },
    async getJson<T = unknown>(
      path: string,
      options?: DesktopAppBackendJsonOptions,
    ): Promise<T> {
      const res = await request({
        method: "GET",
        path,
        query: options?.query,
        headers: mergeJsonHeaders(options?.headers),
        timeoutMs: options?.timeoutMs,
        signal: options?.signal,
      });
      return parseJsonResponse<T>(res);
    },
    async postJson<T = unknown>(
      path: string,
      body?: unknown,
      options?: DesktopAppBackendJsonOptions,
    ): Promise<T> {
      const res = await request({
        method: "POST",
        path,
        body,
        query: options?.query,
        headers: mergeJsonHeaders(options?.headers),
        timeoutMs: options?.timeoutMs,
        signal: options?.signal,
      });
      return parseJsonResponse<T>(res);
    },
    async putJson<T = unknown>(
      path: string,
      body?: unknown,
      options?: DesktopAppBackendJsonOptions,
    ): Promise<T> {
      const res = await request({
        method: "PUT",
        path,
        body,
        query: options?.query,
        headers: mergeJsonHeaders(options?.headers),
        timeoutMs: options?.timeoutMs,
        signal: options?.signal,
      });
      return parseJsonResponse<T>(res);
    },
    async deleteJson<T = unknown>(
      path: string,
      options?: DesktopAppBackendJsonOptions & { body?: unknown },
    ): Promise<T> {
      const res = await request({
        method: "DELETE",
        path,
        body: options?.body,
        query: options?.query,
        headers: mergeJsonHeaders(options?.headers),
        timeoutMs: options?.timeoutMs,
        signal: options?.signal,
      });
      return parseJsonResponse<T>(res);
    },
    async *streamSse<T = string>(
      path: string,
      options: DesktopAppBackendSseOptions<T> = {},
    ): AsyncGenerator<DesktopSseMessage<T>, void, void> {
      if (options.signal?.aborted) {
        throw createAbortError(options.signal.reason);
      }
      const ticket = await withAbortSignal(
        createStreamTicket({ path, query: options.query }),
        options.signal,
      );
      const controller = new AbortController();
      const onParentAbort = () => controller.abort(options.signal?.reason);
      if (options.signal) {
        if (options.signal.aborted) controller.abort(options.signal.reason);
        else options.signal.addEventListener("abort", onParentAbort, { once: true });
      }
      const timer =
        typeof options.timeoutMs === "number" &&
        Number.isFinite(options.timeoutMs) &&
        options.timeoutMs > 0
          ? setTimeout(
              () =>
                controller.abort(
                  Object.assign(new Error(`SSE stream timed out after ${options.timeoutMs}ms`), {
                    code: "TIMEOUT",
                  }),
                ),
              options.timeoutMs,
            )
          : undefined;
      try {
        const method = options.method ?? (options.body !== undefined ? "POST" : "GET");
        const headers = new Headers(options.headers);
        if (!headers.has("Accept")) headers.set("Accept", "text/event-stream");
        const body = buildDirectFetchBody(options.body, method, headers);
        const response = await fetch(ticket.directUrl, {
          method,
          headers,
          body,
          cache: "no-store",
          signal: controller.signal,
        });
        if (!response.ok) {
          const bodyText = await response.text();
          const respHeaders: Record<string, string> = {};
          response.headers.forEach((v, k) => {
            respHeaders[k] = v;
          });
          throw MistyBerryBackendError.fromResponse({
            status: response.status,
            headers: respHeaders,
            bodyText,
          });
        }
        if (!response.body) return;
        yield* parseSseStream<T>(response.body, {
          parseJson: options.parseJson,
          parse: options.parse,
          signal: controller.signal,
        });
      } finally {
        if (timer !== undefined) clearTimeout(timer);
        if (options.signal) options.signal.removeEventListener("abort", onParentAbort);
        if (!controller.signal.aborted) controller.abort();
      }
    },
    createStreamTicket,
    async resolveDirectUrl(input) {
      return (await createStreamTicket(input)).directUrl;
    },
    async openWebSocket(path, options = {}) {
      const { wsUrl } = await createStreamTicket({ path, query: options.query });
      return new WebSocket(wsUrl, options.protocols);
    },
    async openEventStream(path, options = {}) {
      const { directUrl } = await createStreamTicket({ path, query: options.query });
      return new EventSource(directUrl);
    },
  };
}
