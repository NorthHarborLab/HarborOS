<script lang="ts">
  import { fluentEnter } from "@harbor/ui";
  import { AlertTriangle, CheckCircle2, Info, X } from "@lucide/svelte";

  export interface ToastItem {
    readonly id: string;
    readonly title: string;
    readonly body?: string;
    readonly tone: "info" | "success" | "warning" | "error";
    readonly onclick?: () => void;
  }

  interface Props {
    items: readonly ToastItem[];
    ondismiss: (id: string) => void;
  }

  let { items, ondismiss }: Props = $props();
</script>

{#if items.length > 0}
  <div class="toast-stack" role="status" aria-live="polite">
    {#each items as item (item.id)}
      <div
        class={`toast-card acrylic ${item.tone}`}
        {@attach fluentEnter({ x: 32, y: 0, scale: 0.96, duration: 0.2 })}
      >
        <div class="toast-icon">
          {#if item.tone === "success"}
            <CheckCircle2 size={16} />
          {:else if item.tone === "warning" || item.tone === "error"}
            <AlertTriangle size={16} />
          {:else}
            <Info size={16} />
          {/if}
        </div>
        <button
          type="button"
          class="toast-body"
          onclick={() => {
            item.onclick?.();
            ondismiss(item.id);
          }}
        >
          <strong>{item.title}</strong>
          {#if item.body}<span>{item.body}</span>{/if}
        </button>
        <button type="button" class="toast-close" onclick={() => ondismiss(item.id)} aria-label="Close">
          <X size={14} />
        </button>
      </div>
    {/each}
  </div>
{/if}

<style>
  .toast-stack {
    position: fixed;
    right: 14px;
    bottom: 60px;
    z-index: 15000;
    display: flex;
    flex-direction: column;
    gap: 8px;
    width: min(340px, calc(100vw - 28px));
    pointer-events: none;
  }

  .toast-card {
    display: flex;
    align-items: flex-start;
    gap: 10px;
    padding: 11px 12px;
    border: 1px solid var(--border-strong);
    border-left: 3px solid var(--accent);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
    pointer-events: auto;
  }

  .toast-card.success { border-left-color: var(--success); }
  .toast-card.warning { border-left-color: var(--warning); }
  .toast-card.error { border-left-color: var(--danger); }

  .toast-icon {
    margin-top: 2px;
    color: var(--accent);
    flex: none;
  }

  .toast-card.success .toast-icon { color: var(--success); }
  .toast-card.warning .toast-icon { color: var(--warning); }
  .toast-card.error .toast-icon { color: var(--danger); }

  .toast-body {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 0;
    border: none;
    background: transparent;
    text-align: left;
    cursor: pointer;
  }

  .toast-body strong {
    font-size: 13px;
    color: var(--text-strong);
  }

  .toast-body span {
    font-size: 12px;
    color: var(--text-muted);
  }

  .toast-close {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 22px;
    height: 22px;
    padding: 0;
    border: none;
    border-radius: 4px;
    background: transparent;
    color: var(--text-subtle);
    cursor: pointer;
  }

  .toast-close:hover {
    background: var(--control-hover);
    color: var(--text-strong);
  }
</style>
