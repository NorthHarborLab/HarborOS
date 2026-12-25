const scopedActions = new Set(["dev", "preview"]);

export function selectApplications(action, names, availableApplications) {
  const includeShell = names.includes("--shell");
  const includeAll = names.includes("--all");
  const selectedNames = names.filter((name) => name !== "--shell" && name !== "--all");

  if (includeAll && selectedNames.length)
    throw new Error("Module names cannot be combined with --all");
  if (scopedActions.has(action) && !includeAll && !selectedNames.length)
    throw new Error(
      `No modules selected for ${action}. Pass one or more module names, or use --all`,
    );

  const applications = includeAll
    ? availableApplications
    : availableApplications.filter(
        (application) => !selectedNames.length || selectedNames.includes(application.name),
      );
  for (const name of selectedNames)
    if (!applications.some((application) => application.name === name))
      throw new Error(`Unknown module: ${name}`);

  return { applications, includeShell };
}
