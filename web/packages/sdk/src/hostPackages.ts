import type {
  DesktopAptSourceChange,
  DesktopHostPackageInstalledQuery,
  DesktopHostPackageJobAction,
  DesktopHostPackageJobStartInput,
  DesktopHostPackages,
  DesktopHostPackagesMethod,
  DesktopHostPackageSortField,
  DesktopHostPackageSortOrder,
} from "@desktop/contracts";

const validSortFields = new Set<DesktopHostPackageSortField>([
  "name",
  "size",
  "installedSize",
  "version",
]);

const validSortOrders = new Set<DesktopHostPackageSortOrder>(["asc", "desc"]);

const validJobActions = new Set<DesktopHostPackageJobAction>([
  "update",
  "install",
  "upgrade",
  "remove",
  "upgrade-all",
]);

const packageNamePattern = /^[a-z0-9][a-z0-9+.-]{0,127}$/;
const jobIdPattern = /^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$/;

function invalid(): Error {
  return Object.assign(new Error("软件包管理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < minimum || (value as number) > maximum)
    throw invalid();
  return value as number;
}

function packageName(value: unknown): string {
  if (typeof value !== "string" || !packageNamePattern.test(value)) throw invalid();
  return value;
}

function jobId(value: unknown): string {
  if (typeof value !== "string" || !jobIdPattern.test(value)) throw invalid();
  return value;
}

function installedQuery(value: unknown): DesktopHostPackageInstalledQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["search", "sortBy", "sortOrder", "page", "pageSize"]);
  const result: DesktopHostPackageInstalledQuery = {};
  if (source.search !== undefined) {
    if (typeof source.search !== "string" || source.search.length > 200) throw invalid();
    result.search = source.search;
  }
  if (source.sortBy !== undefined) {
    if (
      typeof source.sortBy !== "string" ||
      !validSortFields.has(source.sortBy as DesktopHostPackageSortField)
    )
      throw invalid();
    result.sortBy = source.sortBy as DesktopHostPackageSortField;
  }
  if (source.sortOrder !== undefined) {
    if (
      typeof source.sortOrder !== "string" ||
      !validSortOrders.has(source.sortOrder as DesktopHostPackageSortOrder)
    )
      throw invalid();
    result.sortOrder = source.sortOrder as DesktopHostPackageSortOrder;
  }
  if (source.page !== undefined) result.page = integer(source.page, 1, 1_000_000);
  if (source.pageSize !== undefined) result.pageSize = integer(source.pageSize, 1, 500);
  return Object.keys(result).length ? result : undefined;
}

function sourceChange(value: unknown): DesktopAptSourceChange {
  const input = record(value);
  const action = input.action;
  const text = (key: string, limit: number, optional = false) => {
    const item = input[key];
    if (
      typeof item !== "string" ||
      (!optional && !item.trim()) ||
      item.length > limit ||
      /[\0\r\n]/.test(item)
    )
      throw invalid();
    return item;
  };
  const fields = () => ({
    uri: text("uri", 512),
    suites: text("suites", 256),
    components: text("components", 256, true),
  });
  if (action === "add") {
    exact(input, ["action", "uri", "suites", "components", "types", "signedBy"]);
    return { action, ...fields(), types: text("types", 20), signedBy: text("signedBy", 256, true) };
  }
  const id = text("id", 256);
  const revision = text("revision", 64);
  if (!/^[a-f0-9]{64}$/.test(revision) || !/^[a-f0-9]{64}$/.test(id)) throw invalid();
  if (action === "edit") {
    exact(input, ["action", "id", "revision", "uri", "suites", "components"]);
    return { action, id, revision, ...fields() };
  }
  exact(input, ["action", "id", "revision"]);
  if (action === "enable" || action === "disable" || action === "delete")
    return { action, id, revision };
  throw invalid();
}

function startJobInput(value: unknown): DesktopHostPackageJobStartInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["action", "packages"]);
  if (
    typeof source.action !== "string" ||
    !validJobActions.has(source.action as DesktopHostPackageJobAction)
  )
    throw invalid();
  const action = source.action as DesktopHostPackageJobAction;
  let packages: string[] | undefined;
  if (source.packages !== undefined) {
    if (!Array.isArray(source.packages) || source.packages.length > 100) throw invalid();
    packages = source.packages.map(packageName);
  }
  if (
    (action === "install" || action === "upgrade" || action === "remove") &&
    (!packages || packages.length === 0)
  ) {
    throw invalid();
  }
  if ((action === "update" || action === "upgrade-all") && packages && packages.length > 0) {
    throw invalid();
  }
  return packages === undefined ? { action } : { action, packages };
}

export async function dispatchHostPackages(
  method: DesktopHostPackagesMethod,
  raw: unknown,
  capability?: DesktopHostPackages,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明宿主机软件包管理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostPackages.sources":
      exact(params, []);
      return capability.sources();
    case "hostPackages.changeSource":
      exact(params, ["input"]);
      return capability.changeSource(sourceChange(params.input));
    case "hostPackages.overview":
      exact(params, []);
      return capability.overview();
    case "hostPackages.installed": {
      exact(params, ["query"]);
      const query = installedQuery(params.query);
      return query === undefined ? capability.installed() : capability.installed(query);
    }
    case "hostPackages.upgradable": {
      exact(params, ["search"]);
      if (params.search === undefined) return capability.upgradable();
      if (typeof params.search !== "string" || params.search.length > 200) throw invalid();
      return capability.upgradable(params.search);
    }
    case "hostPackages.search": {
      exact(params, ["query", "limit"]);
      if (
        typeof params.query !== "string" ||
        !params.query.trim() ||
        params.query.length > 200 ||
        /[\0\r\n]/.test(params.query)
      )
        throw invalid();
      const limit = params.limit === undefined ? undefined : integer(params.limit, 1, 200);
      return limit === undefined
        ? capability.search(params.query.trim())
        : capability.search(params.query.trim(), limit);
    }
    case "hostPackages.detail":
      exact(params, ["name"]);
      return capability.detail(packageName(params.name));
    case "hostPackages.startJob":
      exact(params, ["input"]);
      return capability.startJob(startJobInput(params.input));
    case "hostPackages.getJob": {
      exact(params, ["jobId", "afterSeq"]);
      const id = jobId(params.jobId);
      const afterSeq =
        params.afterSeq === undefined ? undefined : integer(params.afterSeq, 0, 10_000_000);
      return afterSeq === undefined ? capability.getJob(id) : capability.getJob(id, afterSeq);
    }
    default:
      throw invalid();
  }
}
