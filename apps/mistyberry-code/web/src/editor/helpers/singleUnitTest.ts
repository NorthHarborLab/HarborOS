import { t } from "./ideActionsAndAi";

export async function prepareTestWorkspace(
  tabs: () => readonly { dirty: boolean; conflict?: unknown; saving?: boolean }[],
  saveDirty: () => Promise<void>,
) {
  const checkConflicts = () => {
    if (tabs().some((tab) => tab.conflict)) {
      throw new Error(
        t("请先解决文件冲突后再运行单测", "Resolve file conflicts before running tests"),
      );
    }
  };
  checkConflicts();
  if (tabs().some((tab) => tab.dirty)) await saveDirty();
  checkConflicts();
  if (tabs().some((tab) => tab.dirty || tab.saving)) {
    throw new Error(t("文件尚未保存，请保存后再运行单测", "Save all changes before running tests"));
  }
}

export function vstestFilter(method: string) {
  // VSTest treats an unescaped opening parenthesis as a filter group.
  // Exclude `.${method}\(` so substring `~` cannot match OtherNamespace.${method}(...).
  return `FullyQualifiedName=${method}|(FullyQualifiedName~${method}\\(&FullyQualifiedName!~.${method}\\()`;
}

export function resolveOwningCSharpTestProject(
  targets: readonly { kind: string; relativePath: string }[],
  relativePath: string,
): string | undefined {
  const normalized = relativePath.replace(/\\/gu, "/");
  const matched = targets
    .filter((item) => item.kind === "dotnet-test" && /\.csproj$/iu.test(item.relativePath))
    .map((item) => {
      const projPath = item.relativePath.replace(/\\/gu, "/");
      const slashIdx = projPath.lastIndexOf("/");
      const dirPrefix = slashIdx >= 0 ? projPath.slice(0, slashIdx + 1) : "";
      return { projPath, dirPrefix };
    })
    .filter(({ dirPrefix }) => normalized.startsWith(dirPrefix))
    .sort((a, b) => b.dirPrefix.length - a.dirPrefix.length)[0];
  return matched?.projPath;
}

export function noTestsExecuted(result: { total?: number; skipped?: number }) {
  return (result.total ?? 0) <= (result.skipped ?? 0);
}
