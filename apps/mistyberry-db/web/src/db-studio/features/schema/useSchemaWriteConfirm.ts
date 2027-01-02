import { ref } from "vue";
import { executeWithWriteConfirmation } from "../../helpers/writeConfirmation";
import type { RunConfirmedWriteFn } from "./schemaTypes";

export interface LocalWritePromptState {
  open: boolean;
  title: string;
  targetLabel: string;
  engineLabel: string;
  operationKindLabel: string;
  serverMessage: string;
  previewText: string;
}

export function useSchemaWriteConfirm(getExternalRunner?: () => RunConfirmedWriteFn | undefined) {
  const promptState = ref<LocalWritePromptState>({
    open: false,
    title: "",
    targetLabel: "",
    engineLabel: "",
    operationKindLabel: "",
    serverMessage: "",
    previewText: "",
  });

  let pendingResolver: ((approved: boolean) => void) | null = null;

  function resolvePrompt(approved: boolean): void {
    promptState.value.open = false;
    const resolver = pendingResolver;
    pendingResolver = null;
    resolver?.(approved);
  }

  async function runConfirmed<T>(options: {
    title: string;
    targetLabel: string;
    engineLabel: string;
    operationKindLabel: string;
    previewText: string;
    attempt: (confirmWrite?: boolean) => Promise<T>;
  }): Promise<{ confirmed: true; value: T } | { confirmed: false }> {
    const external = getExternalRunner?.();
    if (external) {
      return external(options);
    }
    return executeWithWriteConfirmation({
      attempt: options.attempt,
      requestConfirmation: (serverMessage) =>
        new Promise<boolean>((resolve) => {
          if (pendingResolver) {
            pendingResolver(false);
          }
          pendingResolver = resolve;
          promptState.value = {
            open: true,
            title: options.title,
            targetLabel: options.targetLabel,
            engineLabel: options.engineLabel,
            operationKindLabel: options.operationKindLabel,
            serverMessage,
            previewText: options.previewText,
          };
        }),
    });
  }

  return {
    promptState,
    approvePrompt: () => resolvePrompt(true),
    cancelPrompt: () => resolvePrompt(false),
    runConfirmed,
  };
}
