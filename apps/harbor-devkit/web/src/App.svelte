<script lang="ts">
  import { onMount } from "svelte";
  import { createHarborAppClient, type HarborAppContext } from "@harbor/app-sdk";
  import { Blocks, RefreshCw, CodeXml, Bell, FolderOpen, Sparkles, Plus, Trash2, Cpu, Cable, File, Folder, Braces, Check } from "@lucide/svelte";
  import { gsap } from "gsap";
  import { messages } from "./messages";

  type Runtime = {
    username: string; isAdmin: boolean; sudoActive: boolean; pid: number;
    uptimeSeconds: number; dataDirectory: string; grantedCapabilities: string[];
  };
  type Item = { id: string; title: string; content: string; kind: "code" | "api"; createdAt: string };
  type Entry = { name: string; isDirectory: boolean; sizeBytes: number };
  type Action = "notify" | "workspace" | "ask";

  const hostOrigin = document.referrer ? new URL(document.referrer).origin :
    (location.ancestorOrigins?.[0] ?? `${location.protocol}//${location.hostname}:81`);
  const client = createHarborAppClient(hostOrigin);
  const urlParams = typeof window !== "undefined" ? new URLSearchParams(window.location.search) : new URLSearchParams();
  const isWidgetMode = urlParams.get("widget") === "devkit-snippets";
  let context = $state<HarborAppContext>();
  let locale = $derived(context?.locale ?? "zh-CN");
  const t = (key: keyof typeof messages) => messages[key][locale === "en-US" ? 1 : 0];
  const number = (value: number) => new Intl.NumberFormat(locale).format(value);
  let date = $derived(new Intl.DateTimeFormat(locale, {
    dateStyle: "short", timeStyle: "short", timeZone: context?.timeZoneId || "UTC",
  }));
  let runtime = $state<Runtime>();
  let items = $state<Item[]>([]);
  let title = $state(""), content = $state(""), kind = $state<Item["kind"]>("code");
  let confirmId = $state(""), prompt = $state("");
  let loading = $state(true), saving = $state(false);
  let loadError = $state(""), saveError = $state(""), actionError = $state("");
  let action = $state<Action>(), busy = $state(false);
  let files = $state<Entry[]>([]), result = $state("");
  const detail = (error: unknown) => error instanceof Error ? error.message : String(error);

  function applyLaunchIntent(intent: HarborAppContext["intent"]) {
    if (!intent || intent.kind !== "open-file") {
      return;
    }
    const name = intent.params?.name ?? intent.path?.split("/").pop() ?? "imported-file";
    title = name.slice(0, 120);
    kind = name.toLowerCase().endsWith(".json") ? "api" : "code";
    content = (intent.contentPreview ?? `// Opened from: ${intent.path ?? ""}`).slice(0, 65000);
  }

  onMount(() => {
    const stop = client.onContextChanged(next => context = next);
    const stopIntent = client.onIntent(intent => applyLaunchIntent(intent));
    void refresh();
    const motion = gsap.matchMedia();
    motion.add("(prefers-reduced-motion: no-preference)", () => {
      gsap.from("section", { y: 5, opacity: 0, duration: 0.2, stagger: 0.04 });
    });
    return () => { motion.revert(); stop(); stopIntent(); client.destroy(); };
  });

  async function refresh() {
    loading = true;
    loadError = "";
    try {
      context = await client.ready();
      applyLaunchIntent(context.intent);
      await Promise.all([
        client.request<Runtime>({ path: "/status", method: "GET" }).then(data => runtime = data)
          .catch(error => { runtime = undefined; loadError = detail(error); }),
        client.request<Item[]>({ path: "/snippets", method: "GET" }).then(data => items = data)
          .catch(error => loadError = detail(error)),
      ]);
    } catch (error) {
      loadError = detail(error);
    } finally {
      loading = false;
    }
  }

  async function update(id?: string) {
    saving = true;
    saveError = "";
    try {
      if (id) {
        items = await client.request<Item[]>({ path: "/snippets/" + id, method: "DELETE" });
      } else {
        const item = await client.request<Item>({ path: "/snippets", method: "POST", body: { title, content, kind } });
        items.unshift(item);
        title = content = "";
      }
      confirmId = "";
    } catch (error) {
      saveError = detail(error);
    } finally {
      saving = false;
    }
  }

  async function run(next: Action) {
    busy = true;
    action = next;
    actionError = result = "";
    files = [];
    try {
      if (next === "notify") {
        const data = await client.request<{messageId: string}>({
          path: "/notify", method: "POST", body: { title: t("name"), body: t("body") },
        });
        result = data.messageId;
      } else if (next === "workspace") {
        files = (await client.request<{items: Entry[]}>({ path: "/workspace", method: "GET" })).items;
      } else {
        result = (await client.request<{reply: string}>({ path: "/ask-ai", method: "POST", body: { prompt } })).reply;
      }
    } catch (error) {
      actionError = detail(error);
    } finally {
      busy = false;
    }
  }
</script>

<svelte:head><title>{t("name")}</title></svelte:head>
{#if isWidgetMode}
  <main style="padding: 10px; display: flex; flex-direction: column; gap: 6px; height: 100vh; overflow: auto;">
    <div style="display: flex; align-items: center; justify-content: space-between; font-size: 12px;">
      <strong>{t("library")} ({number(items.length)})</strong>
      <button class="button icon" style="width: 24px; height: 24px; min-height: 24px; padding: 0;" onclick={refresh} aria-label={t("refresh")}>
        <RefreshCw size={12}/>
      </button>
    </div>
    {#if loadError}
      <p role="alert" style="margin: 0; font-size: 11px;">{loadError}</p>
    {:else if items.length === 0}
      <p class="empty" style="margin: auto; font-size: 11px;">{t("empty")}</p>
    {:else}
      {#each items.slice(0, 5) as item (item.id)}
        <div style="padding: 6px 8px; border-radius: 6px; border: 1px solid var(--border); background: var(--surface-muted); font-size: 11px;">
          <div style="display: flex; align-items: center; gap: 5px; font-weight: 600;">
            {#if item.kind === "api"}<Braces size={12}/>{:else}<CodeXml size={12}/>{/if}
            <span style="overflow: hidden; text-overflow: ellipsis; white-space: nowrap;">{item.title}</span>
          </div>
          <div style="opacity: 0.7; font-family: var(--font-mono); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; margin-top: 2px;">{item.content.slice(0, 80)}</div>
        </div>
      {/each}
    {/if}
  </main>
{:else}
<main>
  <header>
    <span class="brand"><Blocks size={22}/></span>
    <h1>{t("name")}</h1>
    <button class="button icon" title={t("refresh")} aria-label={t("refresh")} disabled={loading || saving} onclick={refresh}>
      <RefreshCw size={16}/>
    </button>
  </header>
  <section class="runtime">
    <h2><Cpu size={18}/>{t("runtime")}</h2>
    {#if runtime}
      <div class="row identity">
        <strong>{runtime.username}</strong>
        <span>{t(runtime.isAdmin ? "admin" : "user")} · {t(runtime.sudoActive ? "sudo" : "normal")}</span>
        <code>{t("pid")} {runtime.pid} · {number(runtime.uptimeSeconds)} {t("seconds")}</code>
      </div>
      <div class="row grants">
        {t("granted")}
        {#each runtime.grantedCapabilities as grant}<code><Check size={12}/>{grant}</code>
        {:else}{t("none")}{/each}
      </div>
      <div class="path">{t("storage")} · <code>{runtime.dataDirectory}</code></div>
    {:else if loading}
      <span>{t("loading")}</span>
    {/if}
    {#if loadError}<p role="alert">{t("failed")} · {loadError}</p>{/if}
  </section>

  <section class="library">
    <h2><CodeXml size={19}/>{t("library")} <small>{number(items.length)}</small></h2>
    <form onsubmit={event => { event.preventDefault(); void update(); }}>
      <div class="row">
        <input aria-label={t("title")} placeholder={t("title")} bind:value={title} maxlength="120" disabled={saving}/>
        <select aria-label={t("kind")} bind:value={kind} disabled={saving}>
          <option value="code">{t("code")}</option>
          <option value="api">{t("api")}</option>
        </select>
      </div>
      <textarea aria-label={t("content")} placeholder={t("content")} bind:value={content} rows="4" maxlength="65536" spellcheck="false" disabled={saving}></textarea>
      <button class="button primary" disabled={!context || saving || loading || !title.trim() || !content.trim()}><Plus size={16}/>{t("save")}</button>
    </form>
    {#if saveError}<p role="alert">{t("failed")} · {saveError}</p>{/if}
    <div class="list">
      {#each items as item (item.id)}
        <details ontoggle={event => { if (!event.currentTarget.open && confirmId === item.id) confirmId = ""; }}>
          <summary>
            {#if item.kind === "api"}<Braces size={16}/>{:else}<CodeXml size={16}/>{/if}
            <strong>{item.title}</strong><time datetime={item.createdAt}>{date.format(new Date(item.createdAt))}</time>
          </summary>
          <pre>{item.content}</pre>
          <div class="row">
            {#if confirmId === item.id}
              <button class="button" onclick={() => confirmId = ""}>{t("cancel")}</button>
              <button class="button danger" disabled={saving || loading} onclick={() => update(item.id)}>{t("confirm")}</button>
            {:else}
              <button class="button" onclick={() => confirmId = item.id}><Trash2 size={14}/>{t("remove")}</button>
            {/if}
          </div>
        </details>
      {:else}
        {#if !loading && !loadError}<p class="empty">{t("empty")}</p>{/if}
      {/each}
    </div>
  </section>

  <section class="bridge">
    <h2><Cable size={18}/>{t("bridge")}</h2>
    <button class="button" disabled={busy || !context} onclick={() => run("notify")}><Bell size={16}/>{t("notify")}</button>
    <button class="button" disabled={busy || !context} onclick={() => run("workspace")}><FolderOpen size={16}/>{t("workspace")}</button>
    <textarea aria-label={t("prompt")} placeholder={t("prompt")} rows="3" bind:value={prompt} maxlength="4096"></textarea>
    <button class="button primary" disabled={busy || !context || !prompt.trim()} onclick={() => run("ask")}><Sparkles size={16}/>{t("ask")}</button>
    <div aria-live="polite">
      {#if busy}{t("pending")}
      {:else if actionError}<p role="alert">{t("failed")} · {actionError}</p>
      {:else if action === "notify"}<p class="sent">{t("sent")} · {result}</p>
      {:else if action === "workspace"}
        {#each files as file}
          <div class="row entry">
            {#if file.isDirectory}<Folder size={15}/>{:else}<File size={15}/>{/if}
            {file.name}
            <small>{file.isDirectory ? t("folder") : number(file.sizeBytes) + " B"}</small>
          </div>
        {:else}{t("noFiles")}{/each}
      {:else if action === "ask"}<pre>{result}</pre>{/if}
    </div>
  </section>
</main>
{/if}
