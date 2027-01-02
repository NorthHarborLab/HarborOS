import type { DesktopRemoteHostItem } from "@mistyberry/desktop-sdk";
import { computed, ref } from "vue";
import { buildLocalUserTabPresentation, formatHostEndpoint } from "./definitions/hostHelpers";
import { createInitialTerminalSessionState } from "./definitions/terminalProtocol";
import type { TerminalTabDescriptor } from "./definitions/types";

export function useTerminalTabs() {
  const tabs = ref<TerminalTabDescriptor[]>([]);
  // null 表示固定的主机总览。切回总览时保留所有已挂载的终端。
  const activeTabId = ref<string | null>(null);
  const activeTab = computed(() => tabs.value.find((tab) => tab.id === activeTabId.value));
  let sequence = 0;

  function openTab(
    options: Pick<
      TerminalTabDescriptor,
      "kind" | "title" | "subtitle" | "tooltip" | "cwd" | "shell" | "remoteHostId"
    >,
  ) {
    const id = `tab-${++sequence}`;
    tabs.value.push({
      ...createInitialTerminalSessionState(options),
      ...options,
      id,
      reconnectNonce: 0,
    });
    activeTabId.value = id;
  }

  function openLocalUserTab(localUsername: string, localHomePath: string, customCwd?: string) {
    openTab({
      kind: "local-user",
      ...buildLocalUserTabPresentation({ localUsername, localHomePath, customCwd }),
    });
  }

  function openRemoteHostTab(host: DesktopRemoteHostItem) {
    const endpoint = formatHostEndpoint(host);
    openTab({
      kind: "remote-ssh",
      title: host.name,
      subtitle: endpoint,
      tooltip: `${host.name} (${endpoint})`,
      remoteHostId: host.id,
      cwd: host.defaultCwd ?? undefined,
      shell: host.defaultShell ?? undefined,
    });
  }

  function openElevatedTab(sourceId: string) {
    if (activeTab.value?.kind !== "local-user" || activeTab.value.id !== sourceId) return;
    openTab({
      kind: "local-sudo",
      title: "root@localhost",
      subtitle: "本机 · root",
      cwd: "/root",
    });
  }

  function closeTab(tabId: string) {
    const index = tabs.value.findIndex((item) => item.id === tabId);
    if (index < 0) return;
    tabs.value.splice(index, 1);
    if (activeTabId.value === tabId) {
      activeTabId.value = tabs.value[index]?.id ?? tabs.value[index - 1]?.id ?? null;
    }
  }

  return {
    tabs,
    activeTabId,
    activeTab,
    openLocalUserTab,
    openRemoteHostTab,
    openElevatedTab,
    closeTab,
  };
}
