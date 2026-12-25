<script lang="ts">
  import { onDestroy, tick } from "svelte";
  import { formatDesktopDateTime, generateSafeId } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { Plus, Trash2 } from "@lucide/svelte";
  import { desktopStorage } from "../core/storage.svelte";
  import { t } from "../i18n/messages";

  let {}: Record<string, never> = $props();
  type Note = { id: string; title: string; body: string; updatedAtMs: number };
  let notes = $state(desktopStorage.readJson<Note[]>("memos", "notes", []));
  let search = $state("");
  let selected = $state<string>();
  let titleInput = $state<HTMLInputElement>();
  const query = $derived(search.trim().toLocaleLowerCase(harborEnv.locale));
  const visible = $derived(notes.filter(n =>
    (n.title + "\n" + n.body).toLocaleLowerCase(harborEnv.locale).includes(query)
  ).sort((a, b) => b.updatedAtMs - a.updatedAtMs));
  const active = $derived(notes.find(n => n.id === selected) ?? visible[0]);
  const en = $derived(harborEnv.locale === "en-US");
  let timer: ReturnType<typeof setTimeout> | undefined;
  let pending = Promise.resolve();
  let status = $state<"idle" | "dirty" | "saving" | "saved" | "failed">("idle");
  let revision = 0;

  function save() {
    clearTimeout(timer);
    const version = ++revision;
    const snapshot = $state.snapshot(notes);
    status = "saving";
    pending = pending.then(async () => {
      try {
        await desktopStorage.writeJson("memos", "notes", snapshot);
        if (version === revision) status = "saved";
      } catch {
        if (version === revision) status = "failed";
      }
    });
  }

  function edit(note: Note, field: "title" | "body", value: string) {
    selected = note.id;
    note[field] = value;
    note.updatedAtMs = Date.now();
    revision++;
    status = "dirty";
    clearTimeout(timer);
    timer = setTimeout(save, 400);
  }

  onDestroy(() => {
    clearTimeout(timer);
    if (status === "dirty" || status === "failed") save();
  });

  async function create() {
    search = "";
    selected = generateSafeId();
    notes.unshift({ id: selected, title: "", body: "", updatedAtMs: Date.now() });
    save();
    await tick();
    titleInput?.focus();
  }

  function remove(id: string) {
    if (!window.confirm(en ? "Delete this memo?" : "删除这条备忘？")) return;
    notes = notes.filter(n => n.id !== id);
    selected = undefined;
    save();
  }
</script>

<div class="memos tabular-nums">
  <aside>
    <header><button class="button primary" onclick={create}><Plus size={15} />{t("memo.new")}</button></header>
    <input class="input" type="search" aria-label={t("memo.search")} placeholder={t("memo.search")}
      bind:value={search} oninput={() => selected = undefined} />
    <nav>
      {#each visible as note (note.id)}
        <button aria-pressed={active?.id === note.id} onclick={() => selected = note.id}>
          <strong>{note.title.trim() || note.body.trim().split("\n", 1)[0] || t("memo.untitled")}</strong>
          <small>{formatDesktopDateTime(note.updatedAtMs, harborEnv.locale, harborEnv.timeZoneId)}</small>
        </button>
      {/each}
    </nav>
  </aside>
  <section>
    <header>
      <small role="status">
        {#if status === "saved"}{t("common.saved")}
        {:else if status === "failed"}{en ? "Sync failed" : "同步失败"}
        {:else if status === "saving"}{en ? "Saving…" : "保存中…"}{/if}
      </small>
      {#if active || status === "failed"}
        <button class="button" disabled={status === "saving"} onclick={save}>{t("common.save")}</button>
      {/if}
      {#if active}
        <button class="button" aria-label={t("common.delete")} onclick={() => remove(active.id)}><Trash2 size={15} /></button>
      {/if}
    </header>
    {#if active}
      {#key active.id}
        <input bind:this={titleInput} aria-label={en ? "Title" : "标题"} placeholder={t("memo.untitled")}
          value={active.title} oninput={e => edit(active, "title", e.currentTarget.value)} />
        <textarea aria-label={en ? "Memo text" : "正文"} placeholder={t("memo.placeholder")}
          value={active.body} oninput={e => edit(active, "body", e.currentTarget.value)}></textarea>
      {/key}
    {:else}
      <p>{notes.length ? (en ? "No matching memos" : "没有匹配的备忘") : t("memo.empty")}</p>
    {/if}
  </section>
</div>

<style>
  .memos { height: 100%; display: grid; grid-template-columns: clamp(154px, 32%, 300px) 1fr; }
  aside, section { display: flex; flex-direction: column; min-height: 0; min-width: 0; padding: 0 12px; }
  aside { background: var(--surface-muted); border-right: 1px solid var(--border); }
  header { display: flex; align-items: center; gap: 6px; flex: none; height: 44px; }
  header small { flex: 1; }
  nav { overflow: auto; margin-top: 8px; }
  nav button { width: 100%; display: grid; gap: 6px; font: inherit; text-align: left; color: var(--text); background: transparent; border: none; padding: 10px 8px; border-radius: 5px; cursor: pointer; }
  nav button:hover { background: var(--control-hover); }
  nav button[aria-pressed=true] { background: var(--accent-subtle); box-shadow: inset 3px 0 var(--accent); }
  strong { white-space: nowrap; text-overflow: ellipsis; overflow: hidden; }
  small, p { color: var(--text-muted); }
  section input, textarea { font: inherit; color: var(--text); background: transparent; border: none; padding: 8px; }
  section input { font-size: 18px; font-weight: 600; border-bottom: 1px solid var(--border); }
  textarea { flex: 1; resize: none; line-height: 1.65; }
</style>
