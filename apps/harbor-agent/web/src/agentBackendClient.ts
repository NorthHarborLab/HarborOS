import {
  createDesktopClient,
  type DesktopAppBackendRequest,
  type DesktopDevSessionStreamEvent,
} from "@harbor/desktop-sdk";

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

/** A manual Photos lookup never passes through a conversation or returns media to this client. */
export async function openPhotoResults(client: Client, value: string, signal: AbortSignal) {
  const query = value.trim();
  if (!query || query.length > 120 || /\p{Cc}/u.test(query)) throw new Error("invalid_query");
  const appId = "harbor-photos";
  const intent = "open-results";
  if (!(await client.intents.list(intent)).some((item) => item.appId === appId))
    throw new Error("photos_unavailable");
  signal.throwIfAborted();
  const result = await request<{ reference?: string }>(client, {
    path: "/photos/search",
    method: "POST",
    body: { query },
  });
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

  const workbench: Partial<Workbench> = {
    engines: (options) =>
      get("/engines", options?.refresh !== undefined ? { refresh: options.refresh } : undefined),
    discoverEngine: (workspaceId, engine, options) =>
      get("/engines", {
        workspaceId,
        engine,
        ...(options?.refresh !== undefined ? { refresh: options.refresh } : {}),
      }),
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
    createSession: (workspaceId, input) => post("/sessions", { ...input, workspaceId }),
    sessionDetail: (id) => get(session(id)),
    sessionEvents: (id, afterSeq = 0) => get(session(id) + "/events", { afterSeq }),
    sendTurn: (id, body) => post(session(id) + "/turns", body),
    organizeSession: (id, body) => post(session(id) + "/organize", body),
    interruptSession: (id) => post(session(id) + "/interrupt"),
    turnQueue: (id, body) => post(session(id) + "/queue", body),
    dispatchQueuedTurn: (id, clientRequestId, queueRevision, expectedSequence) =>
      post(session(id) + "/dispatch", { clientRequestId, queueRevision, expectedSequence }),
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
