import type { DesktopAiMediaTestContent } from "@mistyberry/desktop-sdk";
import { ref } from "vue";

export type MediaContent = DesktopAiMediaTestContent;

export type MediaContentLoader = (taskId: string, outputIndex: number) => Promise<MediaContent>;

export function useMediaContent(
  loader: MediaContentLoader,
  describeError: (reason: unknown) => string,
  onError?: (reason: unknown) => void,
) {
  const objectUrl = ref("");
  const fileName = ref("");
  const loading = ref(false);
  const error = ref("");
  const displayError = ref("");
  let generation = 0;

  function revoke(): void {
    if (!objectUrl.value) return;
    URL.revokeObjectURL(objectUrl.value);
    objectUrl.value = "";
  }

  async function load(taskId: string, outputIndex: number): Promise<void> {
    const currentGeneration = ++generation;
    loading.value = true;
    error.value = "";
    displayError.value = "";
    revoke();
    try {
      const content = await loader(taskId, outputIndex);
      if (currentGeneration !== generation) return;
      const nextUrl = URL.createObjectURL(new Blob([content.bytes], { type: content.contentType }));
      if (currentGeneration !== generation) {
        URL.revokeObjectURL(nextUrl);
        return;
      }
      objectUrl.value = nextUrl;
      fileName.value = content.fileName;
    } catch (reason) {
      if (currentGeneration === generation) {
        error.value = describeError(reason);
        onError?.(reason);
      }
    } finally {
      if (currentGeneration === generation) loading.value = false;
    }
  }

  function reportDisplayError(message: string): void {
    displayError.value = message;
  }

  function dispose(): void {
    generation += 1;
    loading.value = false;
    revoke();
  }

  return {
    dispose,
    error,
    fileName,
    load,
    loading,
    objectUrl,
    displayError,
    reportDisplayError,
  };
}
