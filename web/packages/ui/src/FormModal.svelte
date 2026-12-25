<script lang="ts">
  import type { Snippet } from "svelte";
  import { Maximize2, Minimize2, X } from "@lucide/svelte";
  import { fluentEnter } from "./motion";

  interface Props {
    open: boolean;
    title: string;
    maximizable?: boolean;
    saving?: boolean;
    resetLabel?: string;
    cancelLabel?: string;
    confirmLabel?: string;
    onclose: () => void;
    onreset?: () => void;
    onconfirm: () => void;
    children: Snippet;
  }

  let {
    open,
    title,
    maximizable = true,
    saving = false,
    resetLabel = "Reset",
    cancelLabel = "Cancel",
    confirmLabel = "Save",
    onclose,
    onreset,
    onconfirm,
    children,
  }: Props = $props();

  let maximized = $state(false);

  function handleBackdropKeydown(e: KeyboardEvent) {
    if (e.key === "Escape" && !saving) {
      onclose();
    }
  }
</script>

{#if open}
  <div
    class="modal-backdrop"
    role="presentation"
    tabindex="-1"
    onkeydown={handleBackdropKeydown}
  >
    <div
      class={["modal-panel", { maximized: maximizable && maximized }]}
      role="dialog"
      aria-modal="true"
      aria-label={title}
      {@attach fluentEnter({ y: 10, duration: 0.18 })}
    >
      <header class="modal-header">
        <h2 class="modal-title">{title}</h2>
        <div class="modal-controls">
          {#if maximizable}
            <button
              type="button"
              class="win-ctrl"
              disabled={saving}
              onclick={() => (maximized = !maximized)}
              aria-label="Toggle maximize"
            >
              {#if maximized}
                <Minimize2 size={14} />
              {:else}
                <Maximize2 size={14} />
              {/if}
            </button>
          {/if}
          <button
            type="button"
            class="win-ctrl close"
            disabled={saving}
            onclick={() => !saving && onclose()}
            aria-label="Close"
          >
            <X size={16} />
          </button>
        </div>
      </header>

      <form
        class="modal-form"
        onsubmit={(e) => {
          e.preventDefault();
          if (!saving) {
            onconfirm();
          }
        }}
      >
        <div class="modal-body">
          {@render children()}
        </div>

        <footer class="modal-footer">
          <div class="footer-left">
            {#if onreset}
              <button type="button" class="button" disabled={saving} onclick={onreset}>
                {resetLabel}
              </button>
            {/if}
          </div>
          <div class="footer-right">
            <button type="button" class="button" disabled={saving} onclick={onclose}>
              {cancelLabel}
            </button>
            <button type="submit" class="button primary" disabled={saving}>
              {confirmLabel}
            </button>
          </div>
        </footer>
      </form>
    </div>
  </div>
{/if}

<style>
  .modal-backdrop {
    position: fixed;
    inset: 0;
    z-index: 2000;
    display: flex;
    align-items: center;
    justify-content: center;
    padding: 24px;
    background: var(--backdrop);
  }

  .modal-panel {
    display: flex;
    flex-direction: column;
    width: min(760px, 100%);
    max-height: min(86vh, 820px);
    background: var(--surface-elevated);
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
    overflow: hidden;
  }

  .modal-panel.maximized {
    width: calc(100vw - 48px);
    height: calc(100vh - 88px);
    max-height: none;
  }

  .modal-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 40px;
    padding: 0 4px 0 16px;
    border-bottom: 1px solid var(--border);
    flex: none;
  }

  .modal-title {
    margin: 0;
    font-size: 15px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .modal-controls {
    display: flex;
    align-items: center;
    gap: 2px;
  }

  .win-ctrl {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 34px;
    height: 30px;
    background: transparent;
    border: none;
    border-radius: 4px;
    cursor: pointer;
    color: var(--text);
  }

  .win-ctrl:hover:not(:disabled) {
    background: var(--control-hover);
  }

  .win-ctrl.close:hover:not(:disabled) {
    background: #c42b1c;
    color: #ffffff;
  }

  .modal-form {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }

  .modal-body {
    flex: 1;
    overflow-y: auto;
    padding: 16px;
  }

  .modal-footer {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 10px 16px;
    border-top: 1px solid var(--border);
    background: var(--surface-muted);
    flex: none;
  }

  .footer-right {
    display: flex;
    align-items: center;
    gap: 8px;
  }
</style>
