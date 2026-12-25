<script lang="ts">
  import { formatDesktopDateTime } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { fluentEnter } from "@harbor/ui";
  import { Bell, CheckCheck, X } from "@lucide/svelte";
  import { systemApi, type InboxMessageDto } from "./systemApi";
  import { t } from "../i18n/messages";

  interface Props {
    open: boolean;
    items: readonly InboxMessageDto[];
    onrefresh: () => Promise<void>;
    onclose: () => void;
  }

  let { open, items, onrefresh, onclose }: Props = $props();
  let busy = $state(false);

  async function handleReadOne(msg: InboxMessageDto) {
    if (msg.isRead || busy) return;
    busy = true;
    try {
      await systemApi.markInboxRead(msg.id);
      await onrefresh();
    } finally {
      busy = false;
    }
  }

  async function handleReadAll() {
    if (busy || items.every((i) => i.isRead)) return;
    busy = true;
    try {
      await systemApi.markAllInboxRead();
      await onrefresh();
    } finally {
      busy = false;
    }
  }
</script>

{#if open}
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="inbox-backdrop" role="presentation" onclick={onclose}></div>
  <aside
    class="inbox-drawer acrylic"
    aria-label={t("inbox.title")}
    {@attach fluentEnter({ y: 10, duration: 0.18 })}
  >
    <header class="inbox-header">
      <div class="header-title">
        <Bell size={16} />
        <h2>{t("inbox.title")}</h2>
      </div>
      <div class="header-actions">
        <button
          type="button"
          class="button"
          disabled={busy || items.every((i) => i.isRead)}
          onclick={handleReadAll}
        >
          <CheckCheck size={14} />
          <span>{t("inbox.markAllRead")}</span>
        </button>
        <button type="button" class="close-btn" onclick={onclose} aria-label="Close">
          <X size={16} />
        </button>
      </div>
    </header>

    <div class="inbox-list">
      {#if items.length === 0}
        <div class="inbox-empty">{t("inbox.empty")}</div>
      {:else}
        {#each items as item (item.id)}
          <button
            type="button"
            class={["inbox-card", { unread: !item.isRead }]}
            onclick={() => handleReadOne(item)}
          >
            <div class="card-top">
              <span class={["sev-tag", item.severity]}>{item.severity.toUpperCase()}</span>
              <span class="card-time tabular-nums">
                {formatDesktopDateTime(item.createdAtMs, harborEnv.locale, harborEnv.timeZoneId)}
              </span>
            </div>
            <div class="card-title">{item.title}</div>
            <div class="card-body">{item.body}</div>
          </button>
        {/each}
      {/if}
    </div>
  </aside>
{/if}

<style>
  .inbox-backdrop {
    position: fixed;
    inset: 0 0 48px 0;
    z-index: 1450;
  }

  .inbox-drawer {
    position: fixed;
    top: 10px;
    right: 10px;
    bottom: 58px;
    z-index: 1550;
    display: flex;
    flex-direction: column;
    width: min(380px, calc(100vw - 20px));
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
    overflow: hidden;
  }

  .inbox-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 44px;
    padding: 0 8px 0 14px;
    border-bottom: 1px solid var(--border);
    flex: none;
  }

  .header-title {
    display: flex;
    align-items: center;
    gap: 8px;
    color: var(--text-strong);
  }

  .header-title h2 {
    margin: 0;
    font-size: 14px;
    font-weight: 600;
  }

  .header-actions {
    display: flex;
    align-items: center;
    gap: 6px;
  }

  .close-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 30px;
    height: 30px;
    background: transparent;
    border: none;
    border-radius: 4px;
    color: var(--text);
    cursor: pointer;
  }

  .close-btn:hover {
    background: var(--control-hover);
  }

  .inbox-list {
    flex: 1;
    overflow-y: auto;
    padding: 10px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  .inbox-empty {
    padding: 48px 16px;
    text-align: center;
    color: var(--text-subtle);
    font-size: 13px;
  }

  .inbox-card {
    display: flex;
    flex-direction: column;
    gap: 5px;
    width: 100%;
    padding: 10px 12px;
    text-align: left;
    background: var(--surface);
    border: 1px solid var(--border);
    border-radius: 6px;
    cursor: pointer;
  }

  .inbox-card.unread {
    border-left: 3px solid var(--accent);
    background: var(--surface-elevated);
  }

  .inbox-card:hover {
    background: var(--control-hover);
  }

  .card-top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    width: 100%;
  }

  .sev-tag {
    padding: 1px 6px;
    font-size: 10px;
    font-weight: 600;
    border-radius: 3px;
    background: var(--accent-soft);
    color: var(--accent);
  }

  .sev-tag.warning {
    background: var(--warning-soft);
    color: var(--warning);
  }

  .sev-tag.critical {
    background: var(--danger-soft);
    color: var(--danger);
  }

  .card-time {
    font-size: 11px;
    color: var(--text-subtle);
  }

  .card-title {
    font-size: 13px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .card-body {
    font-size: 12px;
    line-height: 17px;
    color: var(--text-muted);
    white-space: pre-wrap;
  }
</style>
