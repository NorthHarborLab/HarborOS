import type { DesktopHostPackages } from "@desktop/contracts";
import type { DesktopHostPackageJob, DesktopHostPackageJobAction } from "@desktop/contracts";
import {
  nativeClient,
  pageItems,
  required,
  unavailable,
  type ActionResult,
} from "../hostServices/native";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
export function canUseHostPackages(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostPackages === true &&
    installed.hostPackages === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.package/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

interface Package {
  name: string;
  version: string;
  candidateVersion: string;
  architecture: string;
  status: string;
  summary: string;
  upgradable: boolean;
}
interface History {
  id: string;
  action: DesktopHostPackageJobAction;
  packageName: string;
  exitCode: number;
  status: string;
  outputText: string;
  durationMs: number;
  createdAtMs: number;
}
function makeJob(
  jobId: string,
  action: DesktopHostPackageJobAction,
  packages: string[],
  startedAt: string,
  completedAt: string,
  exitCode: number,
  output: string,
  ok: boolean,
): DesktopHostPackageJob {
  const logs = output.split(/\r?\n/).map((line, i) => ({
    seq: i + 1,
    timestamp: completedAt,
    stream: ok ? ("stdout" as const) : ("stderr" as const),
    line,
  }));
  return {
    jobId,
    action,
    packages,
    startedAt,
    completedAt,
    status: ok ? "succeeded" : "failed",
    errorMessage: ok ? null : output,
    exitCode,
    logs,
    nextSeq: logs.length,
  };
}
export function createHostPackagesBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopHostPackages {
  const api = nativeClient(options, "host.package");
  const sourceApi = nativeClient(options, "host.package.source");
  const root = "/api/system/host/apt";
  const packages = async (filter: string, search?: string, limit = 500) =>
    (await api.get<{ items: Package[] }>(root + "/packages", { filter, search, limit })).items;
  const history = async () => (await api.get<{ items: History[] }>(root + "/history")).items;
  const jobs = new Map<string, DesktopHostPackageJob>();
  return {
    async sources() {
      api.check();
      const { items } = await sourceApi.get<{ items: { filePath: string; entry: string }[] }>(
        root + "/sources",
      );
      api.check();
      return items.map(({ filePath, entry }, i) => {
        const [types = "", uri = "", suites = "", ...components] = entry
          .replace(/^#\s*/, "")
          .replace(/\[.*?\]\s*/, "")
          .split(/\s+/);
        return {
          id: filePath + "-" + i,
          revision: entry,
          file: filePath,
          types,
          uri,
          suites,
          components: components.join(" "),
          signedBy: entry.match(/signed-by=([^\]\s]+)/)?.[1] ?? "",
          enabled: !entry.startsWith("#"),
          editable: false,
        };
      });
    },
    async changeSource() {
      api.check("manage");
      sourceApi.check("manage");
      return unavailable();
    },
    async overview() {
      const [installed, upgrades, logs] = await Promise.all([
        packages("installed"),
        packages("upgradable"),
        history(),
      ]);
      const updated = logs.find((l) => l.action === "update" && l.status === "success");
      return {
        hostAgentConnected: true,
        backend: "apt",
        available: true,
        osPrettyName: null,
        architecture: installed[0]?.architecture ?? null,
        installedCount: installed.length,
        upgradableCount: upgrades.length,
        securityUpgradableCount: 0,
        installedSizeBytes: null,
        lastUpdatedAt: updated ? new Date(updated.createdAtMs).toISOString() : null,
        rebootRequired: false,
        canManage: api.can("manage"),
      };
    },
    async installed(q = {}) {
      const rows = await packages("installed", q.search);
      const field = q.sortBy === "version" ? "version" : "name";
      if (q.sortBy)
        rows.sort((a, b) => a[field].localeCompare(b[field]) * (q.sortOrder === "desc" ? -1 : 1));
      return pageItems(
        rows.map(({ name, version, architecture, status, summary }) => ({
          name,
          version,
          architecture,
          status,
          summary,
          protected: false,
          installedSizeBytes: 0,
        })),
        q.page,
        q.pageSize,
      );
    },
    async upgradable(search) {
      const items = (await packages("upgradable", search)).map((p) => ({
        name: p.name,
        currentVersion: p.version,
        candidateVersion: p.candidateVersion,
        architecture: p.architecture,
        summary: p.summary,
        repository: null,
        isSecurity: false,
      }));
      return { items, total: items.length, securityCount: 0 };
    },
    async search(query, limit) {
      const items = (await packages("installed", query, limit)).map((p) => ({
        name: p.name,
        version: p.version,
        architecture: p.architecture,
        summary: p.summary,
        installed: true,
        installedVersion: p.version,
      }));
      return { query, items, total: items.length };
    },
    async detail(name) {
      const p = required((await packages("installed", name)).find((row) => row.name === name));
      return {
        name,
        version: p.version,
        candidateVersion: p.candidateVersion || null,
        installedVersion: p.version,
        installed: true,
        protected: false,
        architecture: p.architecture,
        section: null,
        priority: null,
        maintainer: null,
        homepage: null,
        installedSizeBytes: null,
        downloadSizeBytes: null,
        depends: [],
        summary: p.summary,
        description: p.summary,
        rawOutput: null,
      };
    },
    async startJob({ action, packages: names = [] }) {
      api.check("manage");
      // The kernel's upgrade is system-wide. A named upgrade uses apt install.
      const verb =
        action === "upgrade-all"
          ? "upgrade"
          : action === "upgrade" && names.length
            ? "install"
            : action;
      const targeted = verb === "install" || verb === "remove";
      if (targeted && !names.length) throw new Error("package_required");
      const startedAt = new Date().toISOString();
      const results: ActionResult[] = [];
      for (const packageName of targeted ? names : [null]) {
        const result = await api.write<ActionResult>(root + "/action", {
          action: verb,
          packageName,
        });
        results.push(result);
        if (!result.ok) break;
      }
      const last = required(results.at(-1));
      const job = makeJob(
        "apt-" + Date.now() + "-" + jobs.size,
        action,
        names,
        startedAt,
        new Date().toISOString(),
        last.exitCode,
        results.map((r) => r.output).join("\n"),
        last.ok,
      );
      if (jobs.size >= 100) jobs.delete(required(jobs.keys().next().value));
      jobs.set(job.jobId, job);
      return job;
    },
    async getJob(id, afterSeq = 0) {
      api.check();
      let job = jobs.get(id);
      if (!job) {
        const h = required((await history()).find((item) => item.id === id));
        job = makeJob(
          id,
          h.action,
          h.packageName ? [h.packageName] : [],
          new Date(h.createdAtMs - h.durationMs).toISOString(),
          new Date(h.createdAtMs).toISOString(),
          h.exitCode,
          h.outputText,
          h.status === "success",
        );
      }
      return { ...job, logs: job.logs.filter((l) => l.seq > afterSeq) };
    },
  };
}
