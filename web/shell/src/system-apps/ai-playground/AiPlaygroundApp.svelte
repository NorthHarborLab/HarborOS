<script lang="ts">
  import { Send, Trash2 } from "@lucide/svelte";
  import {
    systemApi,
    type AiChatMessageInput,
    type AiModelDto,
  } from "../../core/systemApi";
  import { t } from "../../i18n/messages";

  let {}: Record<string, never> = $props();

  interface ChatTurn {
    readonly role: "user" | "assistant";
    readonly content: string;
    readonly metrics?: string;
  }

  let models = $state<AiModelDto[]>([]);
  let selectedModel = $state("");
  let systemPrompt = $state("");
  let draft = $state("");
  let turns = $state<ChatTurn[]>([]);
  let sending = $state(false);
  let errorMsg = $state("");

  async function loadModels() {
    try {
      const cfg = await systemApi.listAiConfig();
      const enabled = cfg.models.filter((m) => m.enabled);
      models = enabled;
      if (!selectedModel && enabled.length > 0) {
        const def = enabled.find((m) => m.isDefault) ?? enabled[0]!;
        selectedModel = def.logicalName;
      }
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Failed to load models";
    }
  }

  $effect(() => {
    void loadModels();
  });

  async function sendMessage() {
    const prompt = draft.trim();
    if (!prompt || !selectedModel || sending) return;
    errorMsg = "";
    draft = "";
    turns = [...turns, { role: "user", content: prompt }];
    sending = true;

    const messages: AiChatMessageInput[] = [];
    if (systemPrompt.trim()) {
      messages.push({ role: "system", content: systemPrompt.trim() });
    }
    for (const turn of turns) {
      messages.push({ role: turn.role, content: turn.content });
    }

    try {
      const res = await systemApi.invokeAiChat({
        modelLogicalName: selectedModel,
        messages,
      });
      turns = [
        ...turns,
        {
          role: "assistant",
          content: res.reply,
          metrics: `${res.promptTokens} in / ${res.completionTokens} out · $${res.costDecimal} · ${res.durationMs}ms`,
        },
      ];
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Inference failed";
    } finally {
      sending = false;
    }
  }
</script>

<div class="pg-layout">
  <header class="pg-bar">
    <div class="pg-controls">
      <label class="inline-select">
        <span>{t("ai.pg.model")}:</span>
        <select bind:value={selectedModel} disabled={models.length === 0 || sending}>
          {#each models as m (m.id)}
            <option value={m.logicalName}>{m.logicalName} ({m.upstreamModel})</option>
          {/each}
        </select>
      </label>

      <input
        type="text"
        class="sys-input"
        placeholder={t("ai.pg.systemPrompt")}
        bind:value={systemPrompt}
      />
    </div>

    <button type="button" class="button" onclick={() => (turns = [])} disabled={sending}>
      <Trash2 size={14} />
      <span>{t("ai.pg.clear")}</span>
    </button>
  </header>

  {#if models.length === 0}
    <div class="empty-hint">{t("ai.pg.noModel")}</div>
  {:else}
    <div class="chat-stream">
      {#each turns as turn, idx (idx)}
        <div class={["bubble", turn.role]}>
          <div class="bubble-text">{turn.content}</div>
          {#if turn.metrics}
            <div class="bubble-metrics tabular-nums">{turn.metrics}</div>
          {/if}
        </div>
      {/each}
    </div>
  {/if}

  {#if errorMsg}
    <div class="err-strip">{errorMsg}</div>
  {/if}

  <footer class="composer">
    <textarea
      rows="3"
      placeholder={t("ai.pg.inputPlaceholder")}
      bind:value={draft}
      disabled={models.length === 0 || sending}
      onkeydown={(e) => {
        if ((e.ctrlKey || e.metaKey) && e.key === "Enter") {
          e.preventDefault();
          void sendMessage();
        }
      }}
    ></textarea>
    <button
      type="button"
      class="button primary send-btn"
      disabled={!draft.trim() || !selectedModel || sending}
      onclick={sendMessage}
    >
      <Send size={14} />
      <span>{t("ai.pg.send")}</span>
    </button>
  </footer>
</div>

<style>
  .pg-layout {
    display: flex;
    flex-direction: column;
    height: 100%;
    padding: 12px;
    gap: 10px;
  }

  .pg-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    flex: none;
  }

  .pg-controls {
    display: flex;
    align-items: center;
    gap: 10px;
    flex: 1;
    min-width: 0;
  }

  .inline-select {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    white-space: nowrap;
    font-size: 13px;
    font-weight: 500;
  }

  .inline-select select {
    width: 220px;
  }

  .sys-input {
    flex: 1;
    min-width: 160px;
  }

  .empty-hint {
    flex: 1;
    display: flex;
    align-items: center;
    justify-content: center;
    color: var(--text-subtle);
    font-size: 13px;
  }

  .chat-stream {
    flex: 1;
    min-height: 0;
    overflow-y: auto;
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 12px;
    background: var(--surface-muted);
    border: 1px solid var(--border);
    border-radius: 6px;
  }

  .bubble {
    max-width: 82%;
    padding: 10px 14px;
    border-radius: 6px;
    font-size: 13px;
    line-height: 19px;
  }

  .bubble.user {
    align-self: flex-end;
    background: var(--accent);
    color: var(--on-accent);
  }

  .bubble.assistant {
    align-self: flex-start;
    background: var(--surface-elevated);
    border: 1px solid var(--border);
    color: var(--text);
  }

  .bubble-text {
    white-space: pre-wrap;
  }

  .bubble-metrics {
    margin-top: 6px;
    font-size: 11px;
    color: var(--text-subtle);
  }

  .err-strip {
    padding: 8px 12px;
    font-size: 12px;
    color: var(--danger);
    background: var(--danger-soft);
    border-radius: 4px;
  }

  .composer {
    display: flex;
    align-items: stretch;
    gap: 8px;
    flex: none;
  }

  .composer textarea {
    flex: 1;
    resize: none;
  }

  .send-btn {
    height: auto;
    padding: 0 18px;
  }
</style>
