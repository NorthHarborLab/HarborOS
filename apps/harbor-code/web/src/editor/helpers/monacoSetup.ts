import type { ProjectOptions } from "./projectConfig";
import * as monaco from "monaco-editor";
import EditorWorker from "monaco-editor/esm/vs/editor/editor.worker?worker";
import CssWorker from "monaco-editor/esm/vs/language/css/css.worker?worker";
import HtmlWorker from "monaco-editor/esm/vs/language/html/html.worker?worker";
import JsonWorker from "monaco-editor/esm/vs/language/json/json.worker?worker";
import TsWorker from "monaco-editor/esm/vs/language/typescript/ts.worker?worker";
import { syncMonacoThemeFromDocument } from "./monacoTheme";

interface MonacoWorkerEnvironment {
  getWorker(_workerId: string, label: string): Worker;
}

let initialized = false;

export function ensureMonacoSetup(): typeof monaco {
  if (!initialized) {
    const scope = self as typeof self & {
      MonacoEnvironment?: MonacoWorkerEnvironment;
    };
    scope.MonacoEnvironment = {
      getWorker(_workerId: string, label: string): Worker {
        if (label === "json") {
          return new JsonWorker();
        }
        if (label === "css" || label === "scss" || label === "less") {
          return new CssWorker();
        }
        if (label === "html" || label === "handlebars" || label === "razor") {
          return new HtmlWorker();
        }
        if (label === "typescript" || label === "javascript") {
          return new TsWorker();
        }
        return new EditorWorker();
      },
    };

    setScriptChecking(false);
    monaco.languages.json.jsonDefaults.setDiagnosticsOptions({
      validate: true,
      allowComments: true,
      trailingCommas: "ignore",
    });

    syncMonacoThemeFromDocument(monaco);
    initialized = true;
  }
  return monaco;
}

export function setScriptChecking(
  enabled: boolean,
  project?: { baseUrl: string; options: ProjectOptions },
) {
  const ts = monaco.languages.typescript;
  for (const defaults of [ts.typescriptDefaults, ts.javascriptDefaults]) {
    defaults.setCompilerOptions({
      ...project?.options.flags,
      ...(project
        ? {
            baseUrl: project.baseUrl,
            paths: {
              ...(project.options.base ? { "*": [project.options.base + "/*"] } : {}),
              ...project.options.paths,
            },
          }
        : {}),
      allowJs: true,
      checkJs: enabled && (project?.options.flags.checkJs ?? true),
      target: ts.ScriptTarget.ESNext,
      module: ts.ModuleKind.ESNext,
      moduleResolution: ts.ModuleResolutionKind.NodeJs,
      // Force 每个独立缓冲成为模块，避免同名顶层声明相互污染。
      moduleDetection: 3,
      jsx: ts.JsxEmit.Preserve,
      noEmit: true,
      skipLibCheck: true,
    });
    defaults.setDiagnosticsOptions({
      noSemanticValidation: !enabled,
      noSyntaxValidation: false,
      // 文件模式未加载依赖，项目模式显示未解析导入。
      diagnosticCodesToIgnore: project ? [] : [2307, 2792, 7016],
    });
  }
}
export { monaco };
