import type {
  DesktopHostDockerContainerItem,
  DesktopHostDockerStackSummary,
} from "@mistyberry/desktop-sdk";

export function matchesStack(stack: DesktopHostDockerStackSummary, keyword: string) {
  return (
    stack.name.toLowerCase().includes(keyword) ||
    (stack.managed &&
      (stack.directory.toLowerCase().includes(keyword) ||
        stack.composeFile.toLowerCase().includes(keyword)))
  );
}

// The Docker search endpoint also matches image names, container names and partial project names.
export function projectContainers(
  items: DesktopHostDockerContainerItem[],
  name: string,
  keyword: string,
  runningOnly: boolean,
) {
  const members = items.filter((item) => item.composeProject === name);
  const running = members.filter((item) => item.state === "running");
  const search = keyword.trim().toLowerCase();
  const visible = (runningOnly ? running : members).filter(
    (item) =>
      !search ||
      [item.name, item.shortId, item.image, item.composeService].some((field) =>
        field?.toLowerCase().includes(search),
      ),
  );
  return { visible, total: members.length, running: running.length };
}

export interface ContainerRow {
  id: string;
  name: string;
  ids: string[];
  member?: DesktopHostDockerContainerItem;
  project?: DesktopHostDockerStackSummary;
  running?: number;
  total?: number;
  expanded?: boolean;
}

export function containerTree(
  items: DesktopHostDockerContainerItem[],
  projects: DesktopHostDockerStackSummary[],
  keyword: string,
  onlyRunning: boolean,
  expansion: Map<string, boolean>,
  descending = false,
) {
  const groups = new Map<string, DesktopHostDockerContainerItem[]>();
  const standalone: DesktopHostDockerContainerItem[] = [];
  const kw = keyword.trim().toLowerCase();
  const visible = (item: DesktopHostDockerContainerItem) =>
    (!onlyRunning || item.state === "running") &&
    (!kw ||
      [item.name, item.id, item.image, item.composeProject, item.composeService].some((value) =>
        value?.toLowerCase().includes(kw),
      ));
  const row = (member: DesktopHostDockerContainerItem): ContainerRow => ({
    id: member.id,
    ids: [member.id],
    name: member.name,
    member,
  });
  for (const item of items) {
    if (!item.composeProject) standalone.push(item);
    else {
      const group = groups.get(item.composeProject) ?? [];
      group.push(item);
      groups.set(item.composeProject, group);
    }
  }
  const result: ContainerRow[] = [];
  const ids: string[] = [];
  let count = 0;
  for (const name of [...groups.keys()].sort(
    (a, b) => a.localeCompare(b) * (descending ? -1 : 1),
  )) {
    const group = groups.get(name)!;
    const matches = group.filter(visible);
    if (!matches.length) continue;
    const children = matches.map((item) => item.id);
    const expanded =
      expansion.get(name) ?? (!!kw || matches.some((item) => item.state === "running"));
    result.push({
      id: "project:" + name,
      ids: children,
      name,
      project: projects.find((project) => project.name === name),
      running: group.filter((item) => item.state === "running").length,
      total: group.length,
      expanded,
    });
    count++;
    ids.push(...children);
    if (expanded) result.push(...matches.map(row));
  }
  for (const item of standalone.filter(visible)) {
    ids.push(item.id);
    result.push(row(item));
  }
  return { result, ids, count };
}
