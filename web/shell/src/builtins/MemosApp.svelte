<script lang="ts">
  import { generateSafeId } from "@harbor/app-sdk";
  import { createReactiveTranslator, harborEnv } from "@harbor/app-sdk/svelte";
  import { FormModal } from "@harbor/ui";
  import { Check, Circle, FilePenLine, Plus, Search, Trash2 } from "@lucide/svelte";
  import { desktopStorage } from "../core/storage.svelte";
  import { t } from "../i18n/messages";
  import { desktopTime, readMemos, type Memo } from "./helpers/agenda";

  const label = createReactiveTranslator({
    "zh-CN": {
      all: "全部", active: "未完成", completed: "已完成", summary: "{a} 条待办 · {c} 条已完成",
      create: "新建备忘", edit: "编辑备忘", remove: "删除备忘", question: "确定删除备忘“{title}”吗？",
      search: "搜索标题或内容", done: "标记为已完成", undo: "标记为未完成", updated: "更新于",
      overdue: "已逾期", upcoming: "即将提醒", reminder: "提醒", invalid: "请选择有效的提醒日期和时间",
      empty: "还没有备忘", none: "没有符合条件的备忘", try: "尝试更换筛选条件", start: "新建一条，记录稍后要做的事",
      title: "标题", content: "内容", prompt: "要记录什么？", details: "补充详细内容（可选）", required: "请输入标题",
      failed: "无法更新备忘", conflict: "这条备忘已更改或已删除，请关闭后重新打开。", temporary: "当前使用临时内存存储，本地更改可能丢失。",
    },
    "en-US": {
      all: "All", active: "Active", completed: "Completed", summary: "{a} active · {c} completed",
      create: "New memo", edit: "Edit memo", remove: "Delete memo", question: "Delete “{title}”?",
      search: "Search title or content", done: "Mark as completed", undo: "Mark as active", updated: "Updated",
      overdue: "Overdue", upcoming: "Upcoming", reminder: "Reminder", invalid: "Choose a valid reminder date and time",
      empty: "No memos yet", none: "No matching memos", try: "Try a different search or filter", start: "Create a memo to remember something for later",
      title: "Title", content: "Content", prompt: "What do you want to remember?", details: "Add details (optional)", required: "Enter a title",
      failed: "Could not update memo", conflict: "This memo was changed or deleted. Close and reopen it.", temporary: "Temporary storage is in use. Local changes may be lost.",
    },
  });

  const tabs = ["all", "active", "completed"] as const;
  let filter = $state<typeof tabs[number]>("all");
  let search = $state("");
  const memos = $derived(readMemos());
  const active = $derived(memos.filter(m => !m.completed).length);
  const counts = $derived({ all: memos.length, active, completed: memos.length - active });
  const query = $derived(search.trim().toLocaleLowerCase(harborEnv.locale));
  const visible = $derived(memos.filter(m => (filter === "all" || (filter === "completed") === m.completed)
    && (m.title + "\n" + m.content).toLocaleLowerCase(harborEnv.locale).includes(query)));

  let now = $state(Date.now());
  $effect(() => {
    const timer = setInterval(() => now = Date.now(), 10000);
    return () => clearInterval(timer);
  });
  const clock = $derived(desktopTime(harborEnv.timeZoneId));
  const date = $derived(new Intl.DateTimeFormat(harborEnv.locale, {
    timeZone: clock.timeZone, dateStyle: "medium", timeStyle: "short",
  }));
  function badge(memo: Memo) {
    const due = Date.parse(memo.reminderAt ?? "");
    if (memo.completed || (memo.reminderDismissedAt && Date.parse(memo.reminderDismissedAt) >= due)) return "reminder";
    return due <= now ? "overdue" : "upcoming";
  }

  let mode = $state<"create" | "edit" | "remove" | null>(null);
  let original = $state<Memo>();
  let title = $state("");
  let content = $state("");
  let reminder = $state("");
  let enabled = $state(false);
  let saving = $state(false);
  let error = $state("");

  function reset() {
    title = original?.title ?? "";
    content = original?.content ?? "";
    enabled = !!original?.reminderAt;
    reminder = original?.reminderAt ? clock.local(Date.parse(original.reminderAt)) : "";
    error = "";
  }

  function open(item?: Memo, remove = false) {
    original = item;
    reset();
    mode = remove ? "remove" : item ? "edit" : "create";
  }

  function close() {
    mode = null;
    error = "";
  }

  async function write(id: string, value: Memo | null) {
    saving = true;
    error = "";
    try {
      await desktopStorage.writeJson("memos", "memo:" + id, value);
      if (mode === "create") {
        filter = "all";
        search = "";
      }
      close();
    } catch {
      error = "failed";
    } finally {
      saving = false;
    }
  }

  function confirm() {
    if (original && memos.find(m => m.id === original?.id)?.updatedAt !== original.updatedAt) {
      error = "conflict";
      return;
    }
    if (mode === "remove" && original) return write(original.id, null);
    if (!title.trim()) {
      error = "required";
      return;
    }
    const unchanged = enabled && original?.reminderAt && reminder === clock.local(Date.parse(original.reminderAt));
    const reminderAt = unchanged ? original?.reminderAt : enabled ? clock.reminder(reminder) : null;
    if (enabled && !reminderAt) {
      error = "invalid";
      return;
    }
    const stamp = new Date().toISOString();
    const id = original?.id ?? generateSafeId();
    return write(id, {
      id, title: title.trim(), content, completed: original?.completed ?? false,
      createdAt: original?.createdAt ?? stamp, updatedAt: stamp, reminderAt,
      reminderDismissedAt: unchanged ? original?.reminderDismissedAt ?? null : null,
    });
  }
</script>

<section class="memo-app">
  <header class="memo-toolbar">
    <p>{label("summary", { a: active, c: counts.completed })}</p>
    <button class="primary-action" disabled={saving} onclick={() => open()}><Plus size={16} />{label("create")}</button>
  </header>
  <div class="memo-filters">
    <label class="memo-search">
      <Search size={16} />
      <input type="search" bind:value={search} placeholder={label("search")} aria-label={label("search")} />
    </label>
    <div class="filter-tabs">
      {#each tabs as tab}
        <button aria-pressed={filter === tab} onclick={() => filter = tab}>{label(tab)} ({counts[tab]})</button>
      {/each}
    </div>
  </div>
  {#if desktopStorage.loaded && !desktopStorage.engineStatus.persistent}
    <p class="storage-notice">{label("temporary")}</p>
  {/if}
  {#if error && !mode}<p class="memo-error" role="alert">{label(error)}</p>{/if}
  <div class="memo-list">
    {#each visible as memo (memo.id)}
      <article class="memo-card">
        <button class="complete-button" disabled={saving} aria-label={label(memo.completed ? "undo" : "done")}
          onclick={() => write(memo.id, { ...memo, completed: !memo.completed, updatedAt: new Date().toISOString() })}>
          {#if memo.completed}<Check size={16} />{:else}<Circle size={16} />{/if}
        </button>
        <button class="memo-main" disabled={saving} onclick={() => open(memo)}>
          <strong class={[{ completed: memo.completed }]}>{memo.title}</strong>
          {#if memo.content}<span>{memo.content}</span>{/if}
          <small>{label("updated")} {date.format(Date.parse(memo.updatedAt))}</small>
          {#if memo.reminderAt}
            <small class={[{ badge: badge(memo) !== "reminder", overdue: badge(memo) === "overdue" }]}>
              {label(badge(memo))} · {date.format(Date.parse(memo.reminderAt))}
            </small>
          {/if}
        </button>
        <div class="memo-actions">
          <button disabled={saving} aria-label={label("edit")} onclick={() => open(memo)}><FilePenLine size={16} /></button>
          <button disabled={saving} aria-label={label("remove")} onclick={() => open(memo, true)}><Trash2 size={16} /></button>
        </div>
      </article>
    {:else}
      <div class="empty-state">
        <FilePenLine size={32} />
        <strong>{label(memos.length ? "none" : "empty")}</strong>
        <span>{label(memos.length ? "try" : "start")}</span>
      </div>
    {/each}
  </div>

  <FormModal open={!!mode} title={label(mode ?? "create")} {saving} maximizable={mode !== "remove"}
    resetLabel={t("common.reset")} cancelLabel={t("common.cancel")}
    confirmLabel={t(mode === "remove" ? "common.delete" : "common.save")}
    onclose={close} onreset={mode === "remove" ? undefined : reset} onconfirm={confirm}>
    {#if error}<p class="memo-error" role="alert">{label(error)}</p>{/if}
    {#if mode === "remove"}
      <p tabindex="-1" {@attach node => node.focus()}>{label("question", { title: original?.title ?? "" })}</p>
    {:else}
      <div class="memo-editor-layout">
        <div class="memo-form">
          <label>
            <span>{label("title")} <b>*</b></span>
            <input bind:value={title} maxlength="100" disabled={saving} placeholder={label("prompt")}
              aria-label={label("title")} aria-required="true" {@attach node => node.focus()} />
            <small>{title.length}/100</small>
          </label>
          <label>
            <span>{label("content")}</span>
            <textarea bind:value={content} maxlength="2000" disabled={saving} rows="8"
              aria-label={label("content")} placeholder={label("details")}></textarea>
            <small>{content.length}/2000</small>
          </label>
        </div>
        <div class="memo-form reminder">
          <label><input type="checkbox" bind:checked={enabled} disabled={saving} />{label("reminder")}</label>
          <input type="datetime-local" aria-label={label("reminder")} bind:value={reminder} disabled={!enabled || saving} />
          <small>{clock.timeZone ?? date.resolvedOptions().timeZone}</small>
        </div>
      </div>
    {/if}
  </FormModal>
</section>

<style>
  .memo-app { container-type: inline-size; overflow-wrap: anywhere; }
  .memo-filters { flex-wrap: wrap; }
  .memo-search { min-width: min(100%, 170px); }
  .memo-main .badge { padding: 3px 7px; border-radius: 4px; color: var(--accent); background: var(--accent-soft); }
  .memo-main .overdue { color: var(--danger); background: var(--danger-soft); }
  .memo-form.reminder { background: var(--surface-muted); gap: 10px; }
  .memo-form.reminder label { display: flex; align-items: center; }
  .memo-form.reminder input[type=checkbox] { width: auto; accent-color: var(--accent); }
.memo-app {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  color: var(--text);
  background: var(--surface);
}
.memo-toolbar {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  min-height: 44px;
  padding: 6px 20px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-elevated);
}
.memo-toolbar p {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.primary-action {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 32px;
  padding: 0 14px;
  color: var(--on-accent);
  border: 1px solid var(--accent);
  border-radius: 4px;
  background: var(--accent);
  line-height: 1;
  text-align: center;
  vertical-align: middle;
  white-space: nowrap;
  cursor: pointer;
}
.primary-action:hover:not(:disabled) {
  background: var(--accent-hover);
  border-color: var(--accent-hover);
}
.memo-filters {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  gap: 14px;
  padding: 12px 24px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-muted);
}
.memo-search {
  display: flex;
  flex: 1;
  align-items: center;
  gap: 8px;
  max-width: 360px;
  padding: 7px 10px;
  color: var(--text-muted);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
}
.memo-search:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.memo-search input {
  width: 100%;
  color: var(--text);
  border: 0;
  outline: 0;
  background: transparent;
}
.filter-tabs {
  display: flex;
  gap: 3px;
}
.filter-tabs button,
.memo-actions button,
.complete-button {
  color: var(--text-muted);
  border: 0;
  background: transparent;
  cursor: pointer;
}
.filter-tabs button {
  padding: 7px 11px;
  border-radius: 4px;
}
.filter-tabs button[aria-pressed="true"] {
  color: var(--accent);
  background: var(--accent-soft);
}
.storage-notice,
.memo-error {
  flex: 0 0 auto;
  margin: 10px 24px 0;
  padding: 9px 11px;
  border-radius: 4px;
  font-size: 12px;
}
.storage-notice {
  color: var(--warning);
  border: 1px solid color-mix(in srgb, var(--warning) 35%, var(--border));
  background: var(--warning-soft);
}
.memo-error {
  color: var(--danger);
  border: 1px solid color-mix(in srgb, var(--danger) 35%, var(--border));
  background: var(--danger-soft);
}
.memo-list {
  min-height: 0;
  padding: 14px 24px 24px;
  overflow: auto;
}
.memo-card {
  display: grid;
  grid-template-columns: 34px minmax(0, 1fr) auto;
  align-items: start;
  gap: 6px;
  margin-bottom: 9px;
  padding: 13px 12px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-elevated);
  box-shadow: var(--shadow-soft);
}
.memo-card:hover {
  border-color: var(--accent-border);
}
.complete-button {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  color: var(--accent);
}
.memo-main {
  display: flex;
  min-width: 0;
  padding: 3px 4px;
  color: inherit;
  text-align: left;
  border: 0;
  background: transparent;
  cursor: pointer;
  flex-direction: column;
  gap: 5px;
}
.memo-main strong {
  color: var(--text-strong);
  font-size: 14px;
}
.memo-main strong.completed {
  color: var(--text-muted);
  text-decoration: line-through;
}
.memo-main span {
  display: -webkit-box;
  overflow: hidden;
  color: var(--text);
  font-size: 12px;
  line-height: 1.55;
  white-space: pre-wrap;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
  line-clamp: 2;
}
.memo-main small {
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.memo-actions {
  display: flex;
  gap: 2px;
}
.memo-actions button {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  border-radius: 4px;
}
.memo-actions button:hover,
.complete-button:hover {
  color: var(--accent);
  background: var(--accent-soft);
}
.empty-state {
  display: flex;
  min-height: 210px;
  color: var(--text-muted);
  align-items: center;
  justify-content: center;
  flex-direction: column;
  gap: 8px;
}
.empty-state strong {
  color: var(--text);
}
.memo-editor-layout {
  display: grid;
  grid-template-columns: minmax(0, 3fr) minmax(260px, 2fr);
  min-width: 0;
}
@container (max-width: 720px) {
  .memo-editor-layout {
    grid-template-columns: minmax(0, 1fr);
  }
}
.memo-form {
  display: grid;
  gap: 12px;
  padding: 14px;
  align-content: start;
  min-width: 0;
  width: 100%;
  grid-template-columns: minmax(0, 1fr);
}
.memo-form label,
.memo-form label > span {
  display: grid;
  gap: 7px;
}
.memo-form label > span {
  display: block;
  color: var(--text-strong);
  font-size: 14px;
  font-weight: 600;
}
.memo-form b {
  color: var(--danger);
}
.memo-form input,
.memo-form textarea {
  min-width: 0;
  width: 100%;
  box-sizing: border-box;
  padding: 9px 10px;
  color: var(--text);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  outline: 0;
  background: var(--control);
  font: inherit;
  font-size: 14px;
}
.memo-form textarea {
  resize: vertical;
  min-height: min(32vh, 340px);
  line-height: 1.7;
}
.memo-form input:focus,
.memo-form textarea:focus {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.memo-form small {
  justify-self: end;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
@container (max-width: 620px) {
  .memo-toolbar,
  .memo-filters {
    padding-right: 14px;
    padding-left: 14px;
  }
  .memo-filters {
    align-items: stretch;
    flex-direction: column;
  }
  .memo-search {
    max-width: none;
  }
  .memo-list {
    padding-right: 14px;
    padding-left: 14px;
  }
  .memo-form {
    min-width: 0;
  }
}
</style>
