import type { DesktopHostPackages, DesktopHostPackagesMethod } from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export function createHostPackagesClient(
  call: <T>(method: DesktopHostPackagesMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostPackages {
  return {
    sources: () => call("hostPackages.sources", {}),
    changeSource: (input) => call("hostPackages.changeSource", { input }),
    overview: () => call("hostPackages.overview", {}),
    installed: (query) =>
      call("hostPackages.installed", query === undefined ? {} : { query: defined({ ...query }) }),
    upgradable: (search) => call("hostPackages.upgradable", search === undefined ? {} : { search }),
    search: (query, limit) =>
      call("hostPackages.search", limit === undefined ? { query } : { query, limit }),
    detail: (name) => call("hostPackages.detail", { name }),
    startJob: (input) =>
      call(
        "hostPackages.startJob",
        {
          input: defined({
            action: input.action,
            packages: input.packages,
          }),
        },
        60_000,
      ),
    getJob: (jobId, afterSeq) =>
      call("hostPackages.getJob", afterSeq === undefined ? { jobId } : { jobId, afterSeq }),
  };
}
