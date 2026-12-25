import "monaco-editor/esm/vs/editor/edcore.main";
import "monaco-editor/esm/vs/basic-languages/sql/sql.contribution";
import "monaco-editor/esm/vs/basic-languages/pgsql/pgsql.contribution";
import "monaco-editor/esm/vs/basic-languages/mysql/mysql.contribution";
import * as monaco from "monaco-editor/esm/vs/editor/editor.api";
import EditorWorker from "monaco-editor/esm/vs/editor/editor.worker?worker";
import { syncMonacoThemeFromDocument } from "./monacoTheme";

interface MonacoWorkerEnvironment {
  getWorker(_workerId: string, _label: string): Worker;
}

let initialized = false;
let themeObserver: MutationObserver | undefined;

export function ensureSqlMonacoSetup(): typeof monaco {
  if (!initialized) {
    const scope = self as typeof self & {
      MonacoEnvironment?: MonacoWorkerEnvironment;
    };
    scope.MonacoEnvironment = {
      getWorker(): Worker {
        return new EditorWorker();
      },
    };

    syncMonacoThemeFromDocument(monaco);

    if (typeof document !== "undefined" && typeof MutationObserver !== "undefined") {
      themeObserver = new MutationObserver(() => {
        syncMonacoThemeFromDocument(monaco);
      });
      themeObserver.observe(document.documentElement, {
        attributes: true,
        attributeFilter: ["data-theme", "style"],
      });
    }

    initialized = true;
  }
  return monaco;
}

export function disposeSqlMonacoThemeObserver(): void {
  themeObserver?.disconnect();
  themeObserver = undefined;
}

export { monaco };
