import type {
  AppFeedbackController,
  StorageBatchOperation,
  StorageService,
  StorageStatus,
} from "@mistyberry/desktop-sdk";
import { ref } from "vue";
import { errorMessage } from "./api";
import { createClientId } from "./clientId";
import {
  CONVERSATION_META_PREFIX,
  historyChunkKey,
  historyMetaKey,
  parseStoredConversation,
  splitHistoryPayload,
  type ConversationHistorySummary,
  type StoredConversation,
} from "./definitions/conversationHistory";
import { AI_TEST_DEFINITIONS } from "./definitions/testTypes";
import { t } from "./i18n";

export function useConversationHistory(storage: StorageService, feedback?: AppFeedbackController) {
  const items = ref<ConversationHistorySummary[]>([]);
  const loading = ref(false);
  const saving = ref(false);
  const error = ref("");
  const status = ref<StorageStatus>();
  let ephemeralWarned = false;

  async function refresh(): Promise<void> {
    loading.value = true;
    error.value = "";
    try {
      status.value = await storage.status();
      if (status.value?.persistent === false && !ephemeralWarned) {
        ephemeralWarned = true;
        void feedback?.tip.warning(
          status.value.reason
            ? t("history.ephemeralWithReason", { reason: status.value.reason })
            : t("history.ephemeral"),
        );
      }
      const result: ConversationHistorySummary[] = [];
      let cursor: string | undefined;
      do {
        const page = await storage.list<ConversationHistorySummary>({
          cursor,
          limit: 500,
          prefix: CONVERSATION_META_PREFIX,
        });
        result.push(...page.items.map((item) => item.value).filter(validSummary));
        cursor = page.cursor ?? undefined;
      } while (cursor);
      items.value = result.sort((left, right) => right.updatedAt.localeCompare(left.updatedAt));
    } catch (reason) {
      items.value = [];
      error.value = errorMessage(reason);
      void feedback?.notifyError(reason, t("history.loadFailed"));
      throw reason;
    } finally {
      loading.value = false;
    }
  }

  async function save(
    value: StoredConversation,
    previous?: ConversationHistorySummary,
  ): Promise<ConversationHistorySummary> {
    saving.value = true;
    error.value = "";
    try {
      const storageId = `${Date.now().toString(36)}-${createClientId()}`;
      const chunks = splitHistoryPayload(value);
      const summary: ConversationHistorySummary = {
        chunkCount: chunks.length,
        conversationId: value.conversationId,
        createdAt: value.createdAt,
        kind: value.kind,
        storageId,
        title: value.title,
        updatedAt: value.updatedAt,
      };
      const operations: StorageBatchOperation[] = chunks.map((data, index) => ({
        key: historyChunkKey(storageId, index),
        ttlMs: null,
        type: "set",
        value: data,
      }));
      operations.push({ key: historyMetaKey(storageId), ttlMs: null, type: "set", value: summary });
      if (previous) operations.push(...removeOperations(previous));
      await storage.batch(operations);
      items.value = [
        summary,
        ...items.value.filter((item) => item.storageId !== previous?.storageId),
      ];
      return summary;
    } catch (reason) {
      const message = t("history.saveFailedContinue", { message: errorMessage(reason) });
      error.value = message;
      void feedback?.tip.warning(message);
      throw reason;
    } finally {
      saving.value = false;
    }
  }

  async function load(summary: ConversationHistorySummary): Promise<StoredConversation> {
    loading.value = true;
    error.value = "";
    try {
      const entries = await Promise.all(
        Array.from({ length: summary.chunkCount }, (_, index) =>
          storage.get<string>(historyChunkKey(summary.storageId, index)),
        ),
      );
      if (entries.some((entry) => !entry || typeof entry.value !== "string"))
        throw new Error(t("history.incompleteRecord"));
      return parseStoredConversation(entries.map((entry) => entry!.value));
    } catch (reason) {
      error.value = errorMessage(reason);
      void feedback?.notifyError(reason, t("history.loadFailed"));
      throw reason;
    } finally {
      loading.value = false;
    }
  }

  async function remove(summary: ConversationHistorySummary): Promise<void> {
    error.value = "";
    try {
      await storage.batch(removeOperations(summary));
      items.value = items.value.filter((item) => item.storageId !== summary.storageId);
    } catch (reason) {
      error.value = errorMessage(reason);
      void feedback?.notifyError(reason, t("history.removeFailed"));
      throw reason;
    }
  }

  return { error, items, load, loading, refresh, remove, save, saving, status };
}

function removeOperations(summary: ConversationHistorySummary): StorageBatchOperation[] {
  return [
    { key: historyMetaKey(summary.storageId), type: "remove" },
    ...Array.from({ length: summary.chunkCount }, (_, index) => ({
      key: historyChunkKey(summary.storageId, index),
      type: "remove" as const,
    })),
  ];
}

function validSummary(value: ConversationHistorySummary): boolean {
  return (
    Boolean(value) &&
    Number.isSafeInteger(value.chunkCount) &&
    value.chunkCount > 0 &&
    typeof value.storageId === "string" &&
    typeof value.conversationId === "string" &&
    typeof value.title === "string" &&
    typeof value.createdAt === "string" &&
    typeof value.updatedAt === "string" &&
    AI_TEST_DEFINITIONS.some((item) => item.id === value.kind)
  );
}
