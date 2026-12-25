import type { DesktopHostServices, DesktopHostServicesMethod } from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export function createHostServicesClient(
  call: <T>(method: DesktopHostServicesMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostServices {
  return {
    list: (query) =>
      call("hostServices.list", query === undefined ? {} : { query: defined({ ...query }) }),
    detail: (unitName) => call("hostServices.detail", { unitName }),
    logs: (unitName, query) =>
      call(
        "hostServices.logs",
        query === undefined ? { unitName } : { unitName, query: defined({ ...query }) },
      ),
    control: (unitName, action) => call("hostServices.control", { unitName, action }, 60_000),
    daemonReload: () => call("hostServices.daemonReload", {}, 60_000),
    setFavorite: (unitName, favorite) => call("hostServices.setFavorite", { unitName, favorite }),
  };
}
