import type {
  DesktopLocalUploadSession,
  DesktopLocalUploadCompleteResult,
} from "@desktop/contracts";
import { request } from "../auth/api";

const localRoot = "/api/storage/local-files/";
export const uploadPath = (id: string) => "uploads/" + encodeURIComponent(id);

export function localClient(signal: AbortSignal) {
  async function localRequest<T>(
    path: string,
    check: () => void,
    method: "GET" | "POST" | "PUT" | "DELETE" = "GET",
    body?: object,
  ): Promise<T> {
    check();
    const binary = body instanceof Uint8Array;
    const result = await request<T>(
      localRoot + path,
      {
        method,
        signal,
        ...(binary
          ? { headers: { "Content-Type": "application/octet-stream" }, body: new Uint8Array(body) }
          : body === undefined
            ? {}
            : { body: JSON.stringify(body) }),
      },
      JSON.parse,
    );
    check();
    return result;
  }

  // Both Save As and bucket downloads create new files without truncating existing data.
  async function createFile(
    directoryPath: string,
    relativePath: string,
    blob: Blob,
    check: () => void,
    sudo?: boolean,
  ) {
    const session = await localRequest<DesktopLocalUploadSession>("uploads", check, "POST", {
      directoryPath,
      relativePath,
      totalBytes: blob.size,
      overwrite: false,
      sudo,
    });
    const path = uploadPath(session.sessionId);
    try {
      for (let part = 1; part <= session.totalParts; part++) {
        const start = (part - 1) * session.chunkSizeBytes;
        const chunk = await blob.slice(start, start + session.chunkSizeBytes).arrayBuffer();
        await localRequest(path + "/parts/" + part, check, "PUT", new Uint8Array(chunk));
      }
      return await localRequest<DesktopLocalUploadCompleteResult>(
        path + "/complete",
        check,
        "POST",
      );
    } catch (error) {
      await localRequest(path, check, "DELETE").catch(() => undefined);
      throw error;
    }
  }
  return { localRequest, createFile };
}
