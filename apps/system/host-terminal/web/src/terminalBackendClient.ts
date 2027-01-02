import {
  createDesktopClient,
  type DesktopCreateTerminalTicketInput,
  type DesktopOpenParams,
  type DesktopTerminalTicket,
} from "@mistyberry/desktop-sdk";

type Client = ReturnType<typeof createDesktopClient>;
type Query = Record<string, string | number | boolean | null | undefined>;

function normalize(params?: DesktopOpenParams): DesktopOpenParams | undefined {
  if (!params) return params;
  const raw = params as Record<string, unknown>;
  const intent = raw.intent ?? raw.handlerId;
  const path = raw.filePath ?? raw.path ?? raw.rootPath;
  if (intent === "open-local-cwd") {
    return { ...raw, intent, cwd: raw.cwd ?? path ?? raw.localPath } as DesktopOpenParams;
  }
  if (intent === "open-remote-files") {
    return { ...raw, intent, localPath: raw.localPath ?? path ?? raw.cwd } as DesktopOpenParams;
  }
  return params;
}

export function createTerminalClient(...options: Parameters<typeof createDesktopClient>): Client {
  const base = createDesktopClient(...options);
  async function request<T>(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    body?: unknown,
    query?: Query,
  ): Promise<T> {
    const { status, bodyText } = await base.appBackend.request({ method, path, body, query });
    let result;
    try {
      result = bodyText.trim() ? JSON.parse(bodyText) : undefined;
    } catch {
      if (status >= 200 && status < 300) throw new Error("invalid_backend_response");
    }
    if (status < 200 || status >= 300) {
      throw Object.assign(new Error(result?.message ?? `HTTP ${status}`), {
        status,
        code: result?.code ?? `http_${status}`,
      });
    }
    return result as T;
  }

  const host = (id: string) => "/hosts/" + encodeURIComponent(id);
  const sftp = (id: string) => "/sftp" + host(id);
  async function createTerminalTicket(input: DesktopCreateTerminalTicketInput) {
    const { ticket, title, targetKind, expiresAt } = await request<
      DesktopTerminalTicket & { ticket: string }
    >("POST", "/ticket", input);
    const stream = await base.appBackend.createStreamTicket({ path: "/ws", query: { ticket } });
    return { ticket, wsPath: stream.wsUrl, wsUrl: stream.wsUrl, title, targetKind, expiresAt };
  }

  return {
    ...base,
    async ready() {
      const context = await base.ready();
      return { ...context, params: normalize(context.params) };
    },
    onWindowOpened(listener) {
      const stopOpened = base.onWindowOpened((params) => listener(normalize(params) ?? params));
      const stopIntent = base.intents.onReceive(({ intent, payload }) => {
        const params = normalize({
          ...(typeof payload === "object" && payload ? payload : {}),
          intent,
        } as DesktopOpenParams);
        if (params) listener(params);
      });
      return () => {
        stopOpened();
        stopIntent();
      };
    },
    permissions: { ...base.permissions, can: () => Promise.resolve(true) },
    hostTerminal: {
      remoteHosts: () => request("GET", "/hosts"),
      secretOptions: () => request("GET", "/secrets"),
      createRemoteHost: (input) => request("POST", "/hosts", input),
      updateRemoteHost: (id, input) => request("PUT", host(id), input),
      deleteRemoteHost: (id, version) => request("DELETE", host(id), undefined, { version }),
      probeRemoteHost: (id, input) => request("POST", host(id) + "/probe", input ?? {}),
      createTicket: createTerminalTicket,
      createTerminalTicket,
    },
    hostSftp: {
      hosts: () => request("GET", "/sftp/hosts"),
      listEntries: (id, path) => request("GET", sftp(id) + "/entries", undefined, { path }),
      createDirectory: (id, path) => request("POST", sftp(id) + "/mkdir", { path }),
      rename: (id, input) => request("POST", sftp(id) + "/rename", input),
      remove: (id, input) => request("POST", sftp(id) + "/delete", input),
      setPermissions: (id, input) => request("POST", sftp(id) + "/permissions", input),
      readText: (id, path) => request("GET", sftp(id) + "/text", undefined, { path }),
      writeText: (id, input) => request("PUT", sftp(id) + "/text", input),
      async createDownloadTicket(hostId, remotePath) {
        const stream = await base.appBackend.createStreamTicket({
          path: sftp(hostId) + "/download",
          query: { path: remotePath },
        });
        return {
          ticket: stream.ticket,
          directUrl: stream.directUrl,
          downloadUrl: stream.directUrl,
          fileName: remotePath.split("/").pop() || "download",
          sizeBytes: 0,
          expiresAt: new Date(stream.expiresAtMs).toISOString(),
        };
      },
      listTransfers: () => request("GET", "/sftp/transfers"),
      startTransfer: (input) => request("POST", "/sftp/transfers", input),
      cancelTransfer: (id) =>
        request("POST", "/sftp/transfers/" + encodeURIComponent(id) + "/cancel"),
    },
    storageAdmin: {
      ...base.storageAdmin,
      localPlaces: () => request("GET", "/local/places"),
      localEntries: (query) => request("GET", "/local/entries", undefined, { ...query }),
    },
  };
}
