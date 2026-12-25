<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { desktopStorage } from "../../browserStorage/storageCoordinator.svelte";
  import { Check, Circle, ExternalLink, Plus } from "@lucide/svelte";
  import { generateSafeId } from "@harbor/app-sdk";

  interface Props {
    onopenapp: (appId: string) => void;
  }

  interface MemoRecord {
    id: string;
    title: string;
    content: string;
    completed: boolean;
    updatedAt: string;
    createdAt: string;
    reminderAt?: string | null;
  }

  let { onopenapp }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");
  let draft = $state("");

  const memos = $derived.by(() => {
    const rows = desktopStorage.listByPrefix<MemoRecord>("memos", "memo:");
    return rows
      .map((r) => r.value)
      .filter((m) => m && !m.completed)
      .sort((a, b) => (b.updatedAt ?? "").localeCompare(a.updatedAt ?? ""))
      .slice(0, 5);
  });

  async function addQuick() {
    const title = draft.trim();
    if (!title) return;
    const id = generateSafeId(8);
    const now = new Date().toISOString();
    draft = "";
    await desktopStorage.writeJson("memos", `memo:${id}`, {
      id,
      title: title.slice(0, 80),
      content: "",
      completed: false,
      createdAt: now,
      updatedAt: now,
      reminderAt: null,
    } satisfies MemoRecord);
  }

  async function toggleDone(memo: MemoRecord) {
    await desktopStorage.writeJson("memos", `memo:${memo.id}`, {
      ...memo,
      completed: !memo.completed,
      updatedAt: new Date().toISOString(),
    } satisfies MemoRecord);
  }
</script>

<div class="w-memos">
  <form
    class="quick-form"
    onsubmit={(e) => {
      e.preventDefault();
      void addQuick();
    }}
  >
    <input
      type="text"
      bind:value={draft}
      placeholder={en ? "Quick memo…" : "快速记录备忘…"}
      aria-label={en ? "Quick memo" : "快速备忘"}
    />
    <button type="submit" class="add-btn" aria-label={en ? "Add memo" : "添加"}>
      <Plus size={14} />
    </button>
  </form>

  <div class="memo-list">
    {#if memos.length === 0}
      <span class="empty">{en ? "All caught up!" : "暂无待办备忘"}</span>
    {:else}
      {#each memos as item (item.id)}
        <div class="memo-item">
          <button type="button" class="check-btn" onclick={() => void toggleDone(item)} aria-label="Toggle">
            {#if item.completed}
              <Check size={12} />
            {:else}
              <Circle size={12} />
            {/if}
          </button>
          <span class="memo-text">{item.title}</span>
        </div>
      {/each}
    {/if}
  </div>

  <button type="button" class="open-btn" onclick={() => onopenapp("memos")}>
    <ExternalLink size={11} />
    {en ? "All memos" : "全部备忘"}
  </button>
</div>

<style>
  .w-memos {
    display: flex;
    flex-direction: column;
    height: 100%;
    padding: 8px 10px;
    gap: 8px;
  }

  .quick-form {
    display: flex;
    gap: 5px;
  }

  .quick-form input {
    min-height: 28px;
    padding: 3px 8px;
    font-size: 12px;
  }

  .add-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 28px;
    height: 28px;
    padding: 0;
    border: 1px solid var(--border-strong);
    border-radius: 4px;
    background: var(--accent);
    color: var(--on-accent);
    cursor: pointer;
    flex: none;
  }

  .memo-list {
    flex: 1;
    display: flex;
    flex-direction: column;
    gap: 4px;
    overflow-y: auto;
  }

  .memo-item {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: 12px;
    padding: 3px 4px;
    border-radius: 4px;
  }

  .memo-item:hover {
    background: var(--control-hover);
  }

  .check-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--accent);
    cursor: pointer;
    flex: none;
  }

  .memo-text {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .empty {
    font-size: 12px;
    color: var(--text-subtle);
    margin: auto;
  }

  .open-btn {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    align-self: flex-end;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--accent);
    font-size: 11px;
    cursor: pointer;
  }
</style>
