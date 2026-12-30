import { readonly, shallowRef, type ShallowRef } from "vue";
import type { TaskImage } from "./types";

export interface ObjectUrlProvider {
  createObjectURL(blob: Blob): string;
  revokeObjectURL(url: string): void;
}

export interface ImageBlobCache {
  readonly urls: Readonly<ShallowRef<Record<string, string>>>;
  getUrl(imageId: string): string | undefined;
  ensureLoaded(image: Pick<TaskImage, "imageId" | "mimeType">): Promise<string | null>;
  evict(imageId: string): void;
  prune(keepImageIds: Iterable<string>): void;
  dispose(): void;
}

const defaultUrlProvider: ObjectUrlProvider = {
  createObjectURL: (blob: Blob) => URL.createObjectURL(blob),
  revokeObjectURL: (url: string) => URL.revokeObjectURL(url),
};

/**
 * Safely fetches task attachment image bytes via `client.appBackend.requestBytes("/images/" + imageId)`,
 * wraps them in a typed `Blob`, caches the resulting `ObjectURL`, and guarantees `URL.revokeObjectURL`
 * cleanup on eviction, workspace switch, and component unmount.
 */
export function createImageBlobCache(
  fetchBytes: (imageId: string, signal: AbortSignal) => Promise<Uint8Array>,
  urlProvider: ObjectUrlProvider = defaultUrlProvider,
): ImageBlobCache {
  const urls = shallowRef<Record<string, string>>({});
  const inFlight = new Map<
    string,
    { promise: Promise<string | null>; controller: AbortController }
  >();
  let disposed = false;

  function setUrl(imageId: string, objectUrl: string) {
    const prev = urls.value[imageId];
    if (prev && prev !== objectUrl) {
      urlProvider.revokeObjectURL(prev);
    }
    urls.value = { ...urls.value, [imageId]: objectUrl };
  }

  function evict(imageId: string): void {
    const pending = inFlight.get(imageId);
    if (pending) {
      pending.controller.abort();
      inFlight.delete(imageId);
    }
    const existing = urls.value[imageId];
    if (existing !== undefined) {
      urlProvider.revokeObjectURL(existing);
      const next = { ...urls.value };
      delete next[imageId];
      urls.value = next;
    }
  }

  function prune(keepImageIds: Iterable<string>): void {
    const keep = new Set(keepImageIds);
    for (const imageId of Object.keys(urls.value)) {
      if (!keep.has(imageId)) {
        evict(imageId);
      }
    }
    for (const imageId of [...inFlight.keys()]) {
      if (!keep.has(imageId)) {
        evict(imageId);
      }
    }
  }

  function ensureLoaded(image: Pick<TaskImage, "imageId" | "mimeType">): Promise<string | null> {
    if (disposed || !image.imageId) {
      return Promise.resolve(null);
    }
    const cached = urls.value[image.imageId];
    if (cached) {
      return Promise.resolve(cached);
    }
    const existingFlight = inFlight.get(image.imageId);
    if (existingFlight) {
      return existingFlight.promise;
    }

    const controller = new AbortController();
    const promise = fetchBytes(image.imageId, controller.signal)
      .then((bytes) => {
        inFlight.delete(image.imageId);
        if (disposed || controller.signal.aborted || bytes.byteLength === 0) {
          return null;
        }
        const safeCopy = new Uint8Array(bytes.byteLength);
        safeCopy.set(bytes);
        const blob = new Blob([safeCopy], {
          type: image.mimeType || "image/png",
        });
        const objectUrl = urlProvider.createObjectURL(blob);
        if (disposed || controller.signal.aborted) {
          urlProvider.revokeObjectURL(objectUrl);
          return null;
        }
        setUrl(image.imageId, objectUrl);
        return objectUrl;
      })
      .catch(() => {
        inFlight.delete(image.imageId);
        return null;
      });

    inFlight.set(image.imageId, { promise, controller });
    return promise;
  }

  function dispose(): void {
    if (disposed) return;
    disposed = true;
    for (const pending of inFlight.values()) {
      pending.controller.abort();
    }
    inFlight.clear();
    for (const objectUrl of Object.values(urls.value)) {
      urlProvider.revokeObjectURL(objectUrl);
    }
    urls.value = {};
  }

  return {
    urls: readonly(urls),
    getUrl: (imageId: string) => urls.value[imageId],
    ensureLoaded,
    evict,
    prune,
    dispose,
  };
}
