import type { DesktopDevGitCommitItem as Commit } from "@mistyberry/desktop-sdk";

export interface GitPatchFile {
  path: string;
  hash: string;
  diff: string;
  truncated: boolean;
}

// 日志按拓扑日期排列，分支筛选只沿父提交回溯，不纳入并行分支的提交。
export function ancestors(log: Commit[], tip: string) {
  if (!tip) return [];
  const reachable = new Set<string>();
  const start = log.find((item) => item.hash.startsWith(tip));
  if (!start) return [];
  reachable.add(start.hash);
  return log.filter((commit) => {
    if (!reachable.has(commit.hash)) return false;
    for (const hash of commit.parents) reachable.add(hash);
    return true;
  });
}

export function filePatch(diff: string, path: string) {
  const blocks = diff.split(/^(?=diff --git )/m);
  // 优先匹配完整的新路径，兼容空格、删除和 Git 的带引号路径。
  const name = path.startsWith('"') && path.endsWith('"') ? path.slice(1, -1) : path;
  return (
    blocks.find((block) => {
      const header = block.split("\n", 1)[0] ?? "";
      if (!header.startsWith("diff --git ")) return false;
      const target = block.match(/^\+\+\+ (.+?)\t?$/m)?.[1];
      const names = ["b/" + name, '"b/' + name + '"'];
      if (target && target !== "/dev/null") return names.includes(target);
      return names.some((suffix) => header.endsWith(" " + suffix));
    }) ?? ""
  );
}

export interface GitTracking {
  upstream: string | null;
  ahead: number;
  behind: number;
}

// 只处理 HEAD 的拓扑日志，先求出未推送集合，再按搜索条件过滤。
// 合并时上游节点可能排在尚未推送的侧枝之前，不能直接取前 ahead 行。
export function outgoingCommits(
  log: Commit[],
  tracking?: GitTracking | null,
  upstreamTip?: string,
) {
  const result = new Set<string>();
  if (!tracking?.upstream || !(tracking.ahead > 0) || !log.length) return result;
  const { upstream, ahead } = tracking;
  const boundary =
    log.find((c) => c.refs.includes(upstream)) ??
    (upstreamTip ? log.find((c) => c.hash.startsWith(upstreamTip)) : undefined);
  if (boundary) {
    const published = new Set(ancestors(log, boundary.hash).map((c) => c.hash));
    const local = log.filter((c) => !published.has(c.hash));
    if (local.length === ahead) return new Set(local.map((c) => c.hash));
    // 分支与日志可能在不同时间点读取，不能在快照冲突时误标。
    if (published.has(log[0]!.hash)) return result;
  }
  // 分叉或历史截断时上游尖端可能不可见。单父链上仍可确定连续的本地提交，
  // 遇到无法判断哪个父分支已发布的合并点就停止，保留分支的完整计数。
  const byHash = new Map(log.map((c) => [c.hash, c]));
  let current = log[0];
  while (current && result.size < ahead && current !== boundary && !result.has(current.hash)) {
    result.add(current.hash);
    if (current.parents.length !== 1) break;
    current = byHash.get(current.parents[0]!);
  }
  return result;
}

// Keep repository paths for patch lookup and translate only when navigating.
export function commitWorkspacePaths(
  files: readonly string[],
  rootPath: string,
  relativePath: string,
  workspacePrefix?: string,
) {
  const root = rootPath.replaceAll("\\", "/").replace(/\/+$/u, "");
  const changed = new Set(files);
  let prefix = workspacePrefix;
  if (prefix === undefined) {
    // Older servers omit --show-prefix. Prefer the longest matching directory
    // suffix, then an exact path when the workspace is the repository itself.
    const parts = root.split("/").filter(Boolean);
    const candidates = parts.map((_, index) => parts.slice(index).join("/") + "/");
    prefix = candidates.find((dir) => changed.has(dir + relativePath));
    if (!prefix && !changed.has(relativePath)) {
      const suffixMatches = files.filter((path) => path.endsWith("/" + relativePath));
      prefix =
        suffixMatches.length === 1
          ? suffixMatches[0]!.slice(0, -relativePath.length)
          : candidates.find((dir) => files.some((path) => path.startsWith(dir)));
    }
  }
  const base = prefix ?? "";
  const toWorkspace = (file: string) => {
    if (!changed.has(file) || !file.startsWith(base)) return null;
    const local = file.slice(base.length);
    if (
      !local ||
      local.includes("\\") ||
      local.split("/").some((part) => !part || part === "." || part === "..")
    )
      return null;
    return local;
  };
  return {
    selected: changed.has(base + relativePath)
      ? base + relativePath
      : (files.find(toWorkspace) ?? files[0]),
    toWorkspace,
  };
}
