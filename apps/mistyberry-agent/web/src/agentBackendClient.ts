import {
  createDesktopClient,
  type DesktopAppBackendRequest,
  type DesktopDevSessionStreamEvent,
  type DesktopDevSession,
  type DesktopDevHistoryPage,
} from "@mistyberry/desktop-sdk";
import { createRequestId } from "./dev-workbench/helpers/turnSubmission";

type Client = ReturnType<typeof createDesktopClient>;
type Workbench = Client["devWorkbench"];
type Editor = Client["devEditor"];
const segment = encodeURIComponent;

async function request<T>(client: Client, input: DesktopAppBackendRequest): Promise<T> {
  const { status, bodyText } = await client.appBackend.request({
    headers: { "Accept-Language": document.documentElement.lang || navigator.language },
    ...input,
  });
  if (status < 200 || status >= 300) {
    let detail: { code?: string; message?: string } = {};
    try {
      detail = JSON.parse(bodyText);
    } catch {
      // The gateway may return an empty or plain-text error.
    }
    throw Object.assign(new Error(detail.message || bodyText || String(status)), {
      code: detail.code,
      status,
    });
  }
  return JSON.parse(bodyText || "null");
}

interface PhotoResult {
  reference?: string;
  expiresAtMs?: number;
}

interface PhotoReceipt extends PhotoResult {
  id: string;
  tool: string;
  status: "running" | "succeeded" | "failed" | "cancelled";
}

function photoRequestId() {
  if (typeof globalThis.crypto?.getRandomValues === "function") return createRequestId();
  // Correlation only. The server issues the separate, one-use result reference.
  return Array.from({ length: 16 }, () =>
    Math.floor(Math.random() * 256)
      .toString(16)
      .padStart(2, "0"),
  ).join("");
}

function recoverable(error: unknown) {
  const status = (error as { status?: number } | null)?.status;
  return !status || status === 408 || status >= 500;
}

// The SDK request bridge has no AbortSignal. Ignore late completions and never replay a POST.
function waitForPhoto<T>(
  signal: AbortSignal,
  ms: number,
  response?: Promise<T>,
): Promise<T | void> {
  signal.throwIfAborted();
  let timeout: ReturnType<typeof setTimeout>;
  let abort: () => void;
  return new Promise<T | void>((resolve, reject) => {
    abort = () => reject(signal.reason);
    timeout = setTimeout(() => (response ? reject(new Error("photos_timeout")) : resolve()), ms);
    signal.addEventListener("abort", abort, { once: true });
    response?.then(resolve, reject);
  }).finally(() => {
    clearTimeout(timeout);
    signal.removeEventListener("abort", abort);
  });
}

async function recoverPhotoResult(
  client: Client,
  id: string,
  signal: AbortSignal,
  deadline: number,
) {
  // The server caps a tool call at 30 s. Poll only within that execution window.
  for (let delay = 0; Date.now() < deadline; delay = Math.min(3000, delay ? delay * 2 : 250)) {
    if (delay) await waitForPhoto(signal, Math.min(delay, deadline - Date.now()));
    signal.throwIfAborted();
    let receipt: PhotoReceipt | void;
    try {
      receipt = await waitForPhoto(
        signal,
        3000,
        request<PhotoReceipt>(client, {
          path: "/receipts/" + id,
          method: "GET",
        }),
      );
    } catch (error) {
      signal.throwIfAborted();
      if (recoverable(error)) continue;
      throw error;
    }
    if (receipt?.id !== id || receipt.tool !== "media.search") throw new Error("invalid_receipt");
    if (receipt.status === "running") continue;
    if (receipt.status !== "succeeded" || !Number.isSafeInteger(receipt.expiresAtMs))
      throw new Error("photos_unavailable");
    return receipt;
  }
  throw new Error("photos_timeout");
}

/** A manual Photos lookup never passes through a conversation or returns media to this client. */
export async function openPhotoResults(client: Client, value: string, signal: AbortSignal) {
  const query = value.trim();
  if (!query || query.length > 120 || /\p{Cc}/u.test(query)) throw new Error("invalid_query");
  const appId = "mistyberry-photos";
  const intent = "open-results";
  if (!(await client.intents.list(intent)).some((item) => item.appId === appId))
    throw new Error("photos_unavailable");
  signal.throwIfAborted();
  const requestId = photoRequestId();
  const deadline = Date.now() + 30_000;
  let result: PhotoResult | void;
  try {
    result = await waitForPhoto(
      signal,
      8000,
      request<PhotoResult>(client, {
        path: "/photos/search",
        method: "POST",
        body: { query, requestId },
      }),
    );
  } catch (error) {
    signal.throwIfAborted();
    if (!recoverable(error)) throw error;
    result = undefined;
  }
  if (result?.reference === undefined)
    result = await recoverPhotoResult(client, requestId, signal, deadline);
  if (
    result.expiresAtMs !== undefined &&
    (!Number.isSafeInteger(result.expiresAtMs) || result.expiresAtMs <= Date.now())
  )
    throw new Error("expired_reference");
  const reference = result?.reference;
  if (typeof reference !== "string" || !/^[0-9a-f]{32}$/.test(reference))
    throw new Error("invalid_reference");
  signal.throwIfAborted();
  await client.intents.send({ appId, intent, payload: { reference } });
}

export async function preview(client: Client, port: number, path = "/") {
  const ticket = await request<{ bootstrapUrl: string }>(client, {
    path: "/preview",
    method: "POST",
    body: { port, path, host: location.hostname },
  });
  const url = new URL(ticket.bootstrapUrl);
  if (!["http:", "https:"].includes(url.protocol)) throw Error("Invalid preview URL");
  window.open(url.href, "_blank", "noopener,noreferrer");
}

/** Keep the SDK's public interfaces while routing all development calls to this package. */
export function createAgentClient(client = createDesktopClient()): Client {
  const streams = new Map<string, EventSource>();
  const subscribers = new Set<(event: DesktopDevSessionStreamEvent) => void>();
  const get = <T>(path: string, query?: DesktopAppBackendRequest["query"]) =>
    request<T>(client, { path, method: "GET", query });
  const post = <T>(path: string, body: unknown = {}) =>
    request<T>(client, { path, method: "POST", body });
  const session = (id: string) => "/sessions/" + segment(id);

  async function submit(path: string, input: unknown) {
    const row = await post<DesktopDevSession & { turnKey?: string }>(path, input);
    if (row?.engine === "custom" && row.status === "running" && row.turnKey) {
      // The POST keeps the verified caller alive for every model and tool round.
      // Session events carry progress and the terminal state even if the window changes sessions.
      void request(client, {
        method: "POST",
        path: session(row.id) + "/run",
        body: { turnKey: row.turnKey },
        timeoutMs: 30 * 60_000,
      }).catch(() => {
        // Never replay a billable request. An unclaimed turn expires on the server.
      });
    }
    return row;
  }

  const workbench: Partial<Workbench> = {
    engines: (options) =>
      get("/engines", options?.refresh !== undefined ? { refresh: options.refresh } : undefined),
    discoverEngine: (workspaceId, engine, options) =>
      get("/engines", {
        workspaceId,
        engine,
        ...(options?.refresh !== undefined ? { refresh: options.refresh } : {}),
      }),
    async changeExtension(workspaceId, engine, kind, name, enabled, reviewId) {
      const result = await post<{ reviewId?: unknown }>("/workbench/changeExtension", {
        args: [workspaceId, engine, kind, name, enabled, reviewId],
      });
      if (result.reviewId != null && typeof result.reviewId !== "string")
        throw Error("invalid_review");
      return result.reviewId ?? null;
    },
    projects: () => get("/projects"),
    createProject: (body) => post("/projects", body),
    updateProject: (id, body) =>
      request(client, { path: "/projects/" + segment(id), method: "PUT", body }),
    deleteProject: (id) => request(client, { path: "/projects/" + segment(id), method: "DELETE" }),
    workspaces: (projectId) => get("/workspaces", { projectId }),
    createWorkspace: (projectId, input) => post("/workspaces", { ...input, projectId }),
    deleteWorkspace: (id) =>
      request(client, { path: "/workspaces/" + segment(id), method: "DELETE" }),
    sessions: (workspaceId) => get("/sessions", { workspaceId }),
    createSession: (workspaceId, input) => submit("/sessions", { ...input, workspaceId }),
    sessionDetail: (id) => get(session(id)),
    sessionEvents: (id, afterSeq = 0) => get(session(id) + "/events", { afterSeq }),
    sendTurn: (id, body) => submit(session(id) + "/turns", body),
    organizeSession: (id, body) => post(session(id) + "/organize", body),
    interruptSession: (id) => post(session(id) + "/interrupt"),
    turnQueue: (id, body) => post(session(id) + "/queue", body),
    advanceGoal: (...args) => submit("/workbench/advanceGoal", { args }),
    dispatchQueuedTurn: (id, clientRequestId, queueRevision, expectedSequence) =>
      submit(session(id) + "/dispatch", { clientRequestId, queueRevision, expectedSequence }),
    onSessionStream(listener) {
      subscribers.add(listener);
      return () => {
        subscribers.delete(listener);
      };
    },
    async streamSession(sessionId, afterSeq = 0, streamId = sessionId + "-" + Date.now()) {
      const source = await client.appBackend.openEventStream(session(sessionId) + "/stream", {
        query: { afterSeq },
      });
      streams.get(streamId)?.close();
      streams.set(streamId, source);
      const emit = (type: DesktopDevSessionStreamEvent["type"], data?: string) => {
        if (streams.get(streamId) !== source) return;
        const event = data ? JSON.parse(data) : undefined;
        if (type !== "event") {
          streams.delete(streamId);
          source.close();
        }
        for (const receive of subscribers) receive({ streamId, sessionId, type, event });
      };
      source.onmessage = ({ data }) => emit("event", data);
      source.addEventListener("done", () => emit("done"));
      source.onerror = () => emit("error");
      return { streamId };
    },
    async stopSessionStream(id) {
      streams.get(id)?.close();
      streams.delete(id);
    },
    gitCheckpoints: (workspaceId) => post("/checkpoints/list", { workspaceId }),
    createCheckpoint: (workspaceId, label, paths) =>
      post("/checkpoints/create", { workspaceId, label, paths }),
    previewCheckpoint: (workspaceId, id) => post("/checkpoints/preview", { workspaceId, id }),
    restoreCheckpoint: (workspaceId, id, revision, scope) =>
      post("/checkpoints/restore", { workspaceId, id, revision, scope }),
    deleteCheckpoint: (workspaceId, groupId) =>
      post("/checkpoints/delete", { workspaceId, groupId }),
    createReview: (body) => post("/reviews/create", body),
    listReviews: (direction, query) => post("/reviews/list", { ...query, direction }),
    reviewThread: (direction, reviewId, input) =>
      post("/reviews/thread", { ...input, direction, reviewId }),
    gitLog: (workspaceId, limit) => post("/git/log", { workspaceId, limit }),
    gitCommitDetail: (workspaceId, hash) => post("/git/commitDetail", { workspaceId, hash }),
    gitRemoveRemote: (workspaceId, name) => post("/git/removeRemote", { workspaceId, name }),
    async workspaceTerminal(projectId, workspaceId, expectedRoot, cols, rows) {
      const socket = await client.appBackend.openWebSocket("/pty/" + segment(workspaceId) + "/ws", {
        query: { projectId, expectedRoot, cols, rows },
      });
      return { socket, wsUrl: socket.url };
    },
  };
  const editor: Partial<Editor> = {
    inspectPath: (rootPath) => post("/editor/inspectPath", { rootPath }),
    fileDiff: (rootPath, relativePath) => post("/editor/fileDiff", { rootPath, relativePath }),
    readFile: (rootPath, relativePath) => post("/editor/readFile", { rootPath, relativePath }),
  };

  function bridge<T extends object>(area: "workbench" | "editor", mapped: Partial<T>): T {
    return new Proxy(mapped as T, {
      get(target, key, receiver) {
        if (typeof key !== "string" || key in target) return Reflect.get(target, key, receiver);
        if (key === "then" || key.startsWith("__")) return undefined;
        if (area === "editor") {
          return (input: unknown, ...rest: unknown[]) =>
            post(
              "/editor/" + segment(key),
              input && typeof input === "object" ? input : { args: [input, ...rest] },
            );
        }
        if (/^git[A-Z]/.test(key)) {
          const action = key.charAt(3).toLowerCase() + key.slice(4);
          return (workspaceId: string, input?: object) =>
            post("/git/" + segment(action), { ...input, workspaceId });
        }
        return (...args: unknown[]) => post("/workbench/" + segment(key), { args });
      },
    });
  }

  return {
    ...client,
    devWorkbench: bridge<Workbench>("workbench", workbench),
    devEditor: bridge<Editor>("editor", editor),
    permissions: { ...client.permissions, can: async () => true },
  };
}

export const agentClient = createAgentClient();

/** Agent-only actions use the package gateway and never send a local filesystem path. */
export function pinProject(id: string, version: number, pinned: boolean) {
  return request(agentClient, {
    path: "/workbench/pinProject",
    method: "POST",
    body: { args: [id, version, pinned] },
  });
}

export function archivedHistory(workspace: string, cursor?: string) {
  return request<DesktopDevHistoryPage>(agentClient, {
    path: "/workbench/archivedHistory",
    method: "POST",
    body: { args: [workspace, cursor] },
  });
}

export function archiveHistory(
  workspace: string,
  externalId: string,
  revision: string,
  archived: boolean,
) {
  return request(agentClient, {
    path: "/workbench/archiveHistory",
    method: "POST",
    body: { args: [workspace, { externalId, revision, archived }] },
  });
}

/** Backend keeps each approval bound to the exact plan. Never replay a run on transport failure. */
export function verifyPage<T>(
  action: "history" | "clear" | "review" | "run" | "cancel",
  body: unknown,
) {
  return request<T>(agentClient, {
    path: "/verification/" + action,
    method: "POST",
    body,
    timeoutMs: 35000,
  });
}
