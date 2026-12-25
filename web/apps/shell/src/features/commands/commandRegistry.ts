import { shallowRef } from "vue";
import { encodeAppIntent, type DesktopOpenParams, type DesktopCommand } from "@desktop/contracts";

export interface RegisteredCommand extends DesktopCommand {
  key: string;
  appId: string;
  owner: string;
  execute(): void;
}

export function createCommandRegistry() {
  const commands = shallowRef<RegisteredCommand[]>([]);
  return {
    commands,
    register(
      owner: string,
      appId: string,
      values: DesktopCommand[],
      execute: (id: string) => void,
    ) {
      commands.value = [
        ...commands.value.filter((item) => item.owner !== owner),
        ...values.map((item) => ({
          ...item,
          appId,
          owner,
          key: `${owner}:${item.id}`,
          execute: () => execute(item.id),
        })),
      ];
    },
    remove(owner: string, ids?: string[]) {
      commands.value = commands.value.filter(
        (item) => item.owner !== owner || (ids && !ids.includes(item.id)),
      );
    },
    clear() {
      commands.value = [];
    },
  };
}

export interface CommandEntry {
  group?: string;
  id: string;
  title: string;
  detail: string;
  keywords?: string[];
  run(): void | Promise<void>;
}

export function searchCommands(entries: CommandEntry[], query: string): CommandEntry[] {
  const words = query.trim().toLocaleLowerCase().split(/\s+/).filter(Boolean);
  return entries
    .map((entry, index) => {
      const title = entry.title.toLocaleLowerCase();
      const text = [title, entry.group, entry.detail, ...(entry.keywords ?? [])]
        .join(" ")
        .toLocaleLowerCase();
      return {
        entry,
        index,
        match: words.every((word) => text.includes(word)),
        score: words.length && title.startsWith(words.join(" ")) ? 0 : 1,
      };
    })
    .filter((item) => item.match)
    .sort((a, b) => a.score - b.score || a.index - b.index)
    .map((item) => item.entry);
}

export function parseDeveloperCommand(
  query: string,
): { appId: string; params: DesktopOpenParams } | undefined {
  const match = /^>(port|edit|term|db|http|logs)\s+(.+)$/i.exec(query.trim());
  const value = match?.[2]?.trim();
  if (!value || value.length > 2048 || /[\0\r\n]/.test(query)) return;
  switch (match?.[1]?.toLowerCase()) {
    case "port": {
      if (!/^\d+$/.test(value) || Number(value) < 1 || Number(value) > 65535) return;
      return {
        appId: "host-ports",
        params: encodeAppIntent({ intent: "preview-port", port: Number(value) }),
      };
    }
    case "edit":
      return {
        appId: "code-studio",
        params: encodeAppIntent({ intent: "open-workspace", rootPath: value }),
      };
    case "term":
      return {
        appId: "host-terminal",
        params: encodeAppIntent({ intent: "open-local-cwd", cwd: value }),
      };
    case "db":
      return {
        appId: "db-studio",
        params: encodeAppIntent({ intent: "open-sqlite-file", filePath: value }),
      };
    case "http":
      if (!/^https?:\/\//i.test(value) || !URL.canParse(value)) return;
      return {
        appId: "api-client",
        params: encodeAppIntent({ intent: "debug-http-endpoint", baseUrl: value }),
      };
    case "logs":
      return {
        appId: "host-logs",
        params: encodeAppIntent({ intent: "open-service-logs", unitName: value }),
      };
  }
}

export function groupedCommands(entries: CommandEntry[], query: string) {
  const groups = new Map<string, CommandEntry[]>();
  for (const item of searchCommands(entries, query)) {
    const key = item.group ?? "桌面操作";
    const items = groups.get(key) ?? [];
    items.push(item);
    groups.set(key, items);
  }
  return [...groups.values()].flat();
}
