<script lang="ts">
  import { Send, Trash2, Plus, Pencil, Copy, Settings2, PanelLeft } from "@lucide/svelte";
  import {
    systemApi,
    type AiChatMessageInput,
    type AiModelDto,
  } from "../../core/systemApi";
  import { t } from "../../i18n/messages";

  import { tick, untrack } from "svelte";
  import { copyTextSafe, generateSafeId, type HarborLaunchIntent } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { FormModal } from "@harbor/ui";
  import { desktopStorage } from "../../core/storage.svelte";
  import { hostApi } from "../../core/hostApi";

  let { initialIntent, intentSequence = 0 }: { initialIntent?: HarborLaunchIntent; intentSequence?: number } = $props();
  const en = $derived(harborEnv.locale === "en-US");

  type Turn = {
    role:"user" | "assistant";
    content:string;
    metrics?: { model:string; input:number; output:number; duration:number; cost:string };
  };
  type Conversation = { id:string; title:string; turns:Turn[] };
  function blank(title = ""): Conversation {
    return {id:generateSafeId(), title, turns:[]};
  }
  const stored = desktopStorage.readJson<Conversation[]>("ai-playground","convs:v1",[]);
  const history = Array.isArray(stored) ? stored.filter(c => c && typeof c.title === "string" && typeof c.id === "string" &&
    Array.isArray(c.turns) && c.turns.every(turn => typeof turn?.content === "string")) : [];
  let conversations = $state<Conversation[]>(history.length ? history : [blank()]);
  let activeId = $state(untrack(() => conversations[0]!.id));
  const active = $derived(conversations.find(c => c.id === activeId) ?? conversations[0]!);
  let drafts = $state<Record<string,string>>({});
  let sidebar = $state(true);
  let settings = $state(false);
  let dialog = $state<"rename" | "delete" | "clear" | null>(null);
  let name = $state("");
  let models = $state<AiModelDto[]>([]);
  let selectedModel = $state("");
  let systemPrompt = $state("");
  let temperature = $state(0.7);
  let sending = $state("");
  let errorMsg = $state("");
  let storageFailed = $state(false);
  let copied = $state.raw<Turn>();
  let stream: HTMLDivElement;
  let queue = Promise.resolve();
  const newTitle = $derived(en ? "New chat" : "新对话");

  function persist() {
    const snapshot = $state.snapshot(conversations);
    // Do not save a pending message through a concurrent rename or new chat.
    const pending = snapshot.find(c => c.id === sending);
    if (pending?.turns.at(-1)?.role === "user") pending.turns.pop();
    queue = queue.then(async () => {
      try {
        await desktopStorage.writeJson("ai-playground","convs:v1",snapshot);
        storageFailed = false;
      } catch { storageFailed = true; }
    });
  }

  function select(id: string) {
    activeId = id;
    drafts[id] ??= "";
    dialog = null;
    errorMsg = "";
  }

  function create(title = "") {
    const conv = blank(title);
    if (conversations.length === 1 && !active.title && !active.turns.length && !drafts[active.id]) {
      delete drafts[active.id];
      conversations = [conv];
    } else {
      conversations.unshift(conv);
    }
    select(conv.id);
    return conv.id;
  }

  function confirm() {
    if (dialog === "rename") {
      if (!name.trim()) return;
      active.title = name.trim();
    } else if (dialog === "delete") {
      delete drafts[active.id];
      conversations = conversations.filter(c => c.id !== active.id);
      if (conversations.length) select(conversations[0]!.id);
      else create();
    } else if (dialog === "clear") {
      active.turns = [];
    }
    dialog = null;
    persist();
  }

  async function loadModels() {
    try {
      const cfg = await systemApi.listAiConfig();
      models = cfg.models.filter(m => m.enabled && cfg.providers.some(p => p.enabled && p.id === m.providerId));
      selectedModel = (models.find(m => m.isDefault) ?? models[0])?.logicalName ?? "";
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Cannot load models" : "加载模型失败");
    }
  }
  $effect(() => { untrack(() => void loadModels()); });

  let lastSequence: number | undefined;
  $effect(() => {
    const intent = initialIntent;
    const sequence = intentSequence;
    if (!intent || intent.isDirectory || lastSequence === sequence) return;
    if (intent.kind !== "open-file" && intent.kind !== "custom") return;
    lastSequence = sequence;
    untrack(() => void prefill(intent));
  });

  async function prefill(intent: HarborLaunchIntent) {
    const path = intent.params?.relativePath ?? intent.path ?? intent.params?.path ?? intent.params?.filePath;
    let content = intent.params?.content ?? intent.params?.text ?? intent.params?.fileContent ?? intent.contentPreview;
    if (!path && content === undefined) return;
    const title = intent.params?.name || path?.split("/").pop() || (en ? "Explain file" : "解释文件");
    const id = create(title);
    const prefix = en ? "Explain this file" : "请解释以下文件的内容";
    try {
      if (content === undefined && path) content = (await hostApi.readFileText(path)).content;
      if (drafts[id] === "") drafts[id] = prefix + " · " + title + "\n\n" + (content ?? "");
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : (en ? "Cannot read file" : "无法读取文件");
    }
  }

  $effect(() => {
    void active.id;
    void active.turns.length;
    void tick().then(() => stream?.scrollTo(0,stream.scrollHeight));
  });

  async function copy(turn: Turn) {
    copied = undefined;
    if (await copyTextSafe(turn.content)) copied = turn;
    else errorMsg = en ? "Copy failed" : "复制失败";
  }

  async function sendMessage() {
    const chat = active;
    const prompt = drafts[chat.id]?.trim();
    if (!prompt || !selectedModel || sending) return;
    errorMsg = "";
    sending = chat.id;
    drafts[chat.id] = "";
    chat.turns.push({ role:"user", content:prompt });
    const messages: AiChatMessageInput[] = chat.turns.map(({role,content}) => ({role,content}));
    if (systemPrompt.trim()) messages.unshift({role:"system",content:systemPrompt.trim()});
    try {
      const res = await systemApi.invokeAiChat({ modelLogicalName:selectedModel, messages, temperature });
      chat.title ||= prompt.slice(0,44);
      chat.turns.push({role:"assistant",content:res.reply,metrics:{
        model:res.modelLogicalName,input:res.promptTokens,output:res.completionTokens,
        duration:res.durationMs,cost:res.costDecimal,
      }});
      persist();
    } catch (err) {
      chat.turns.pop();
      drafts[chat.id] = prompt;
      errorMsg = err instanceof Error ? err.message : (en ? "Inference failed" : "推理失败");
    } finally { sending = ""; }
  }
</script>

{#snippet markdown(content:string)}
  {#each content.split("```") as block,index}
    {#if index % 2}
      <pre><code>{block.replace(/^[\w+#.-]*\r?\n/,"")}</code></pre>
    {:else}
      {#each block.split("\n") as line}
        {#if /^#{1,6} /.test(line)}
          <strong class="heading">{line.replace(/^#+ /,"")}</strong>
        {:else}
          <div class="paragraph">{#each line.replace(/^[-*] /,"• ").split(/(\*\*[^*]+\*\*|`[^`]+`)/g) as part}{#if part.startsWith("**") && part.endsWith("**")}<strong>{part.slice(2,-2)}</strong>{:else if part.startsWith("`") && part.endsWith("`")}<code>{part.slice(1,-1)}</code>{:else}{part}{/if}{/each}</div>
        {/if}
      {/each}
    {/if}
  {/each}
{/snippet}

<div class="playground tabular-nums">
  {#if sidebar}
    <aside>
      <button class="button primary" onclick={() => { create(); persist(); }}><Plus size={16}/>{newTitle}</button>
      <small>{en ? "Conversation history" : "会话历史"} · {conversations.length}</small>
      <div class="history">
        {#each conversations as chat (chat.id)}
          <button class="item" aria-pressed={chat.id === active.id} title={chat.title || newTitle}
            onclick={() => select(chat.id)}>{chat.title || newTitle}</button>
        {/each}
      </div>
      <div class="row">
        <button class="button" onclick={() => { name = active.title; dialog = "rename"; }}><Pencil size={14}/>{en ? "Rename" : "重命名"}</button>
        <button class="button" disabled={sending === active.id} aria-label={t("common.delete")} onclick={() => dialog = "delete"}><Trash2 size={14}/></button>
      </div>
    </aside>
  {/if}
  <main>
    <header class="row">
      <button class="button" aria-expanded={sidebar} aria-label={en ? "History" : "会话历史"} onclick={() => sidebar = !sidebar}><PanelLeft size={16}/></button>
      <select aria-label={t("ai.pg.model")} bind:value={selectedModel} disabled={!models.length || !!sending}>
        {#each models as model (model.id)}
          <option value={model.logicalName}>{model.logicalName} · {model.upstreamModel}</option>
        {/each}
      </select>
      <button class="button" aria-label={en ? "Parameters" : "参数设置"} aria-expanded={settings} onclick={() => settings = !settings}><Settings2 size={16}/></button>
      <button class="button" disabled={!active.turns.length || sending === active.id} onclick={() => dialog = "clear"}>{t("ai.pg.clear")}</button>
    </header>
    {#if settings}
      <section>
        <label>{t("ai.pg.systemPrompt")}<textarea rows="3" bind:value={systemPrompt}></textarea></label>
        <label class="row">{en ? "Temperature" : "温度"} · {temperature.toLocaleString(harborEnv.locale)}
          <input type="range" min="0" max="2" step="0.1" bind:value={temperature}/>
        </label>
      </section>
    {/if}
    {#if storageFailed}<span role="alert">{en ? "History could not be saved" : "会话记录保存失败"}</span>{/if}
    {#if !models.length}<small>{t("ai.pg.noModel")}</small>{/if}
    <div class="stream" bind:this={stream}>
      {#each active.turns as turn}
        <article class={["bubble",turn.role]}>
          <div class="row">
            <strong>{turn.role === "user" ? (en ? "You" : "你") : turn.metrics?.model ?? "AI"}</strong>
            <button class="table-row-action" onclick={() => copy(turn)}><Copy size={12}/>
              {copied === turn ? (en ? "Copied" : "已复制") : (en ? "Copy" : "复制")}</button>
          </div>
          {#if turn.role === "assistant"}{@render markdown(turn.content)}{:else}<div class="paragraph">{turn.content}</div>{/if}
          {#if turn.metrics}
            <small class="metrics">{turn.metrics.duration.toLocaleString(harborEnv.locale)} ms ·
              {en ? "Input" : "输入"} {turn.metrics.input.toLocaleString(harborEnv.locale)} /
              {en ? "Output" : "输出"} {turn.metrics.output.toLocaleString(harborEnv.locale)} tokens · ${turn.metrics.cost}</small>
          {/if}
        </article>
      {:else}
        <div class="empty"><strong>{active.title || newTitle}</strong><small>{t("ai.pg.inputPlaceholder")}</small></div>
      {/each}
      {#if sending === active.id}<small role="status">{en ? "Generating…" : "生成中…"}</small>{/if}
    </div>
    {#if errorMsg}<span role="alert">{errorMsg}</span>{/if}
    <footer class="row">
      <textarea rows="4" placeholder={t("ai.pg.inputPlaceholder")} bind:value={drafts[active.id]}
        disabled={sending === active.id} onkeydown={event => {
          if (!event.isComposing && (event.ctrlKey || event.metaKey) && event.key === "Enter") {
            event.preventDefault();
            void sendMessage();
          }
        }}></textarea>
      <button class="button primary" disabled={!drafts[active.id]?.trim() || !selectedModel || !!sending} onclick={sendMessage}><Send size={15}/>{t("ai.pg.send")}</button>
    </footer>
  </main>
  <FormModal open={!!dialog} title={dialog === "rename" ? (en ? "Rename" : "重命名") : dialog === "clear" ? t("ai.pg.clear") : t("common.delete")}
    onclose={() => dialog = null} onconfirm={confirm} cancelLabel={t("common.cancel")} confirmLabel={t("common.confirm")}>
    {#if dialog === "rename"}<input required bind:value={name} placeholder={newTitle}/>{:else}{active.title || newTitle}{/if}
  </FormModal>
</div>

<style>
  .playground { height:100%; display:flex; position:relative; container-type:inline-size; }
  aside, main, section, .empty { display:flex; flex-direction:column; gap:12px; }
  aside { width:clamp(178px,23%,260px); padding:12px; background:var(--surface-muted); border-right:1px solid var(--border); }
  main { min-width:0; flex:1; padding:12px; overflow:auto; }
  .history, .stream { flex:1; overflow:auto; }
  .item { width:100%; text-align:left; color:var(--text); padding:10px; border:none; border-radius:6px; background:transparent; cursor:pointer; white-space:nowrap; text-overflow:ellipsis; overflow:hidden; }
  .item:hover { background:var(--surface); }
  .item[aria-pressed=true] { background:var(--accent-subtle); box-shadow:inset 3px 0 var(--accent); }
  .row { display:flex; align-items:center; gap:8px; flex-wrap:wrap; }
  section { background:var(--surface-muted); padding:12px; border-radius:8px; }
  select, input[type=range], footer textarea { flex:1; min-width:100px; }
  .stream { min-height:130px; padding:0 8px; }
  .empty { text-align:center; margin-top:10%; font-size:18px; }
  .bubble { max-width:88%; width:fit-content; min-width:min(230px,100%); background:var(--surface); border:1px solid var(--border); border-radius:12px 12px 12px 3px; padding:12px 16px; margin:10px 0; overflow-wrap:anywhere; line-height:1.6; user-select:text; }
  .bubble .row { justify-content:space-between; margin-bottom:6px; }
  .user { margin-left:auto; background:var(--accent-subtle); border-color:var(--accent-border); border-radius:12px 12px 3px 12px; }
  .paragraph { white-space:pre-wrap; min-height:1em; }
  .heading { display:block; margin:8px 0; font-size:16px; }
  pre, code { background:var(--surface-muted); border-radius:5px; padding:2px 4px; }
  pre { overflow:auto; padding:12px; }
  small { color:var(--text-muted); font-size:12px; }
  .metrics { display:block; padding-top:8px; margin-top:10px; border-top:1px solid var(--border); }
  [role=alert] { color:var(--danger); }
  .playground :global(.modal-backdrop) { position:absolute; }
  @container (max-width:560px) {
    aside { position:absolute; z-index:2; inset:54px auto 0 0; box-shadow:0 6px 18px #0002; }
    .bubble { max-width:100%; }
  }
</style>
