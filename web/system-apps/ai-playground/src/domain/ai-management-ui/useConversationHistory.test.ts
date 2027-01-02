import type { StorageBatchOperation, StorageService } from "@mistyberry/desktop-sdk";
import { expect, it, vi } from "vitest";
import {
  createStoredConversation,
  historyChunkKey,
  historyMetaKey,
  type ConversationHistorySummary,
} from "./definitions/conversationHistory";
import { defaultConfiguration } from "./definitions/testTypes";
import { useConversationHistory } from "./useConversationHistory";

function summary(storageId: string, updatedAt: string, chunkCount = 1): ConversationHistorySummary {
  return {
    chunkCount,
    conversationId: `conversation-${storageId}`,
    createdAt: "2026-10-18T01:00:00Z",
    kind: "text",
    storageId,
    title: storageId,
    updatedAt,
  };
}

function storageMock(overrides: Partial<StorageService> = {}): StorageService {
  return {
    batch: vi.fn().mockResolvedValue(undefined),
    clear: vi.fn().mockResolvedValue(undefined),
    get: vi.fn().mockResolvedValue(null),
    list: vi.fn().mockResolvedValue({ cursor: null, items: [] }),
    remove: vi.fn().mockResolvedValue(false),
    set: vi.fn().mockResolvedValue({ revision: 1 }),
    status: vi.fn().mockResolvedValue({
      backend: "opfs-sqlite",
      persistent: true,
      quotaBytes: 10 * 1024 * 1024,
      usedBytes: 0,
    }),
    ...overrides,
  };
}

it("loads every metadata page and sorts conversations by the applied update time", async () => {
  const older = summary("older", "2026-10-18T01:00:00Z");
  const newer = summary("newer", "2026-10-18T03:00:00Z");
  const list = vi
    .fn()
    .mockResolvedValueOnce({
      cursor: "next-page",
      items: [{ expiresAt: null, key: historyMetaKey(older.storageId), revision: 1, value: older }],
    })
    .mockResolvedValueOnce({
      cursor: null,
      items: [{ expiresAt: null, key: historyMetaKey(newer.storageId), revision: 1, value: newer }],
    });
  const history = useConversationHistory(storageMock({ list }));

  await history.refresh();

  expect(list).toHaveBeenNthCalledWith(1, {
    cursor: undefined,
    limit: 500,
    prefix: "conversation-meta:v1:",
  });
  expect(list).toHaveBeenNthCalledWith(2, {
    cursor: "next-page",
    limit: 500,
    prefix: "conversation-meta:v1:",
  });
  expect(history.items.value.map((item) => item.storageId)).toEqual(["newer", "older"]);
});

it("replaces an existing conversation with one atomic permanent chunk batch", async () => {
  const batch = vi.fn().mockResolvedValue(undefined);
  const history = useConversationHistory(storageMock({ batch }));
  const previous = summary("previous", "2026-10-18T01:00:00Z", 2);
  const stored = createStoredConversation({
    composer: "继续追问",
    configuration: defaultConfiguration("text"),
    conversationId: previous.conversationId,
    createdAt: previous.createdAt,
    kind: "text",
    turns: [],
    updatedAt: "2026-10-18T02:00:00Z",
  });

  const saved = await history.save(stored, previous);
  const operations = batch.mock.calls[0]?.[0] as StorageBatchOperation[];
  const writes = operations.filter((operation) => operation.type === "set");

  expect(batch).toHaveBeenCalledOnce();
  expect(writes.length).toBe(saved.chunkCount + 1);
  expect(writes.every((operation) => operation.ttlMs === null)).toBe(true);
  expect(operations).toContainEqual({ key: historyMetaKey(previous.storageId), type: "remove" });
  expect(operations).toContainEqual({
    key: historyChunkKey(previous.storageId, 0),
    type: "remove",
  });
  expect(operations).toContainEqual({
    key: historyChunkKey(previous.storageId, 1),
    type: "remove",
  });
});
