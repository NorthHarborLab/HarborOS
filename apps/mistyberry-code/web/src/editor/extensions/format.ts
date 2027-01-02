const parsers: Record<string, string> = {
  js: "babel",
  cjs: "babel",
  mjs: "babel",
  jsx: "babel",
  ts: "babel-ts",
  mts: "babel-ts",
  cts: "babel-ts",
  tsx: "babel-ts",
  json: "json",
  jsonc: "jsonc",
  json5: "json5",
  css: "css",
  scss: "scss",
  less: "less",
  html: "html",
  htm: "html",
  vue: "vue",
  yaml: "yaml",
  yml: "yaml",
  md: "markdown",
  markdown: "markdown",
  graphql: "graphql",
  gql: "graphql",
};
export function parserFor(path: string) {
  const extension = path.split(".").pop()?.toLowerCase() ?? "";
  return Object.hasOwn(parsers, extension) ? parsers[extension] : undefined;
}
export async function formatSource(
  path: string,
  source: string,
  tabWidth: number,
  useTabs: boolean,
) {
  const parser = parserFor(path);
  if (!parser) throw Error("当前语言尚未提供格式化器");
  const [prettier, babel, estree, html, postcss, markdown, yaml, graphql] = await Promise.all([
    import("prettier/standalone"),
    import("prettier/plugins/babel"),
    import("prettier/plugins/estree"),
    import("prettier/plugins/html"),
    import("prettier/plugins/postcss"),
    import("prettier/plugins/markdown"),
    import("prettier/plugins/yaml"),
    import("prettier/plugins/graphql"),
  ]);
  return prettier.format(source, {
    filepath: path,
    parser,
    tabWidth,
    useTabs,
    endOfLine: "auto",
    plugins: [babel, estree, html, postcss, markdown, yaml, graphql],
  });
}
