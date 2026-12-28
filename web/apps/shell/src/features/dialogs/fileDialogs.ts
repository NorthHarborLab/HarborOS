import { shallowRef } from "vue";
import type {
  DesktopDialogs,
  DesktopFileDialogResultItem,
  DesktopSaveFileDialogOptions,
  DesktopLocalFileList,
  DesktopLocalFilePlaces,
} from "@desktop/contracts";
import { localClient } from "../storageAdmin/localClient";
import { ApiError, request } from "../auth/api";
import { requestUrl } from "../auth/requestUrl";

export type FileDialogMode = "openFile" | "openFiles" | "selectDirectory" | "saveFile";

export interface FileDialog {
  mode: FileDialogMode;
  appName: string;
  options: DesktopSaveFileDialogOptions;
  places(): Promise<DesktopLocalFilePlaces>;
  entries(path: string, page: number, showHidden: boolean): Promise<DesktopLocalFileList>;
  confirm(
    paths: string[],
    preview?: boolean,
    derive?: boolean,
    largeVideo?: boolean,
    allowPublish?: boolean,
  ): Promise<void>;
  cancel(): void;
}

export function createFileDialogs() {
  const active = shallowRef<FileDialog>();
  function bind(
    appId: string,
    appName: string,
    signal: AbortSignal,
    check: () => void,
  ): DesktopDialogs {
    async function show(mode: FileDialogMode, options: DesktopSaveFileDialogOptions = {}) {
      check();
      if (active.value) throw Object.assign(new Error("dialog_busy"), { code: "BUSY" });
      const controller = new AbortController();
      const session = controller.signal;
      return new Promise<DesktopFileDialogResultItem[]>((resolve) => {
        function finish(items: DesktopFileDialogResultItem[]) {
          if (active.value !== dialog) return;
          clearTimeout(timer);
          signal.removeEventListener("abort", cancel);
          controller.abort();
          active.value = undefined;
          resolve(items);
        }
        const cancel = () => finish([]);
        const dialog: FileDialog = {
          mode,
          appName,
          options,
          cancel,
          places() {
            check();
            return request("/api/storage/local-files/places", { method: "GET", signal: session });
          },
          entries(path, page, showHidden) {
            check();
            return request(
              requestUrl("/api/storage/local-files/entries", {
                path,
                page,
                pageSize: 100,
                showHidden,
              }),
              { method: "GET", signal: session },
            );
          },
          async confirm(
            paths,
            preview = false,
            derive = false,
            largeVideo = false,
            allowPublish = false,
          ) {
            check();
            if (session.aborted || !paths.length || (mode !== "openFiles" && paths.length !== 1))
              return;
            const items = await Promise.all(
              paths.map(async (path) => {
                const isDirectory = mode === "selectDirectory";
                const issue = () =>
                  request<Omit<DesktopFileDialogResultItem, "path"> & { path?: string }>(
                    "/api/system/file-grants",
                    {
                      method: "POST",
                      signal: session,
                      body: JSON.stringify({
                        appId,
                        path,
                        isDirectory,
                        ...(isDirectory && options.backgroundIndex
                          ? { backgroundIndex: true }
                          : {}),
                        ...(isDirectory && options.backgroundIndex && preview
                          ? {
                              preview: true,
                              media: true,
                              ...(derive ? { derive: true } : {}),
                              ...(largeVideo ? { largeVideo: true } : {}),
                              ...(allowPublish && derive ? { allowPublish: true } : {}),
                            }
                          : {}),
                        writable: mode === "saveFile",
                      }),
                    },
                  );
                const grant = await issue().catch(async (error: unknown) => {
                  if (
                    mode !== "saveFile" ||
                    !(error instanceof ApiError) ||
                    error.status !== 404 ||
                    error.code !== "file_missing"
                  )
                    throw error;
                  // Older kernels can only issue grants for existing entries.
                  const slash = path.lastIndexOf("/");
                  await localClient(session).createFile(
                    path.slice(0, slash) || "/",
                    path.slice(slash + 1),
                    new Blob(),
                    check,
                  );
                  check();
                  return issue();
                });
                if (!grant.grantToken || grant.isDirectory !== isDirectory)
                  throw new Error("invalid_file_grant");
                return {
                  path: grant.path ?? path,
                  name: grant.name,
                  isDirectory,
                  sizeBytes: grant.sizeBytes,
                  grantToken: grant.grantToken,
                };
              }),
            );
            check();
            finish(items);
          },
        };
        const timer = setTimeout(cancel, 300_000);
        signal.addEventListener("abort", cancel, { once: true });
        active.value = dialog;
      });
    }
    const single = async (mode: FileDialogMode, options?: DesktopSaveFileDialogOptions) =>
      (await show(mode, options))[0] ?? null;
    return {
      openFile: (options) => single("openFile", options),
      openFiles: (options) => show("openFiles", options),
      selectDirectory: (options) => single("selectDirectory", options),
      saveFile: (options) => single("saveFile", options),
    };
  }
  return { active, bind };
}
