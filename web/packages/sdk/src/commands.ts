import type {
  DesktopCommand,
  DesktopCommandMethod,
  DesktopCommands,
  DesktopMethod,
} from "@desktop/contracts";

export function createCommandsClient(
  call: <T>(method: DesktopMethod, params?: unknown) => Promise<T>,
): DesktopCommands {
  return {
    register: (commands) => call("commands.register", { commands }),
    unregister: (ids) => call("commands.unregister", { ids }),
    open: (query = "") => call("commands.open", { query }),
  };
}

export function parseCommands(value: unknown): DesktopCommand[] {
  if (!Array.isArray(value) || value.length > 50) throw invalid();
  const ids = new Set<string>();
  return value.map((raw: unknown) => {
    if (!raw || typeof raw !== "object" || Array.isArray(raw)) throw invalid();
    const item = raw as Record<string, unknown>;
    if (
      Object.keys(item).some((key) => !["id", "title", "keywords"].includes(key)) ||
      typeof item.id !== "string" ||
      !/^[a-zA-Z0-9_.:-]{1,80}$/.test(item.id) ||
      ids.has(item.id) ||
      typeof item.title !== "string" ||
      !item.title.trim() ||
      item.title.length > 100 ||
      (item.keywords !== undefined &&
        (!Array.isArray(item.keywords) ||
          item.keywords.length > 12 ||
          !item.keywords.every((word: unknown) => typeof word === "string" && word.length <= 60)))
    )
      throw invalid();
    ids.add(item.id);
    return {
      id: item.id,
      title: item.title.trim(),
      ...(item.keywords ? { keywords: [...item.keywords] as string[] } : {}),
    };
  });
}

export function dispatchCommands(
  method: DesktopCommandMethod,
  raw: unknown,
  api?: DesktopCommands,
) {
  if (!api) throw Object.assign(new Error("命令面板暂不可用"), { code: "NOT_SUPPORTED" });
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) throw invalid();
  const params = raw as Record<string, unknown>;
  if (Object.keys(params).length !== 1) throw invalid();
  switch (method) {
    case "commands.register":
      return api.register(parseCommands(params.commands));
    case "commands.unregister": {
      const ids = params.ids;
      if (
        !Array.isArray(ids) ||
        ids.length > 50 ||
        !ids.every((id: unknown) => typeof id === "string" && /^[a-zA-Z0-9_.:-]{1,80}$/.test(id))
      )
        throw invalid();
      return api.unregister(ids);
    }
    case "commands.open":
      if (typeof params.query !== "string" || params.query.length > 100) throw invalid();
      return api.open(params.query);
  }
}

function invalid() {
  return Object.assign(new Error("命令参数无效"), { code: "INVALID_ARGUMENT" });
}
