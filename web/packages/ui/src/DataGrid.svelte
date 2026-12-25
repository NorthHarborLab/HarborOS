<script module lang="ts">
  export interface DataGridColumn<T> {
    readonly key: string;
    readonly title: string;
    readonly width?: string;
    readonly align?: "left" | "right" | "center";
    readonly numeric?: boolean;
    readonly render?: (row: T) => string;
  }
</script>

<script lang="ts" generics="TRow extends object">
  import type { Snippet } from "svelte";

  interface Props {
    rows: readonly TRow[];
    columns: readonly DataGridColumn<TRow>[];
    rowKey: (row: TRow) => string;
    rowHeight?: number;
    emptyText?: string;
    loading?: boolean;
    toolbar?: Snippet;
    actions?: Snippet<[TRow]>;
    actionsTitle?: string;
    actionsWidth?: string;
  }

  let {
    rows,
    columns,
    rowKey,
    rowHeight = 38,
    emptyText = "No records",
    loading = false,
    toolbar,
    actions,
    actionsTitle = "Actions",
    actionsWidth = "160px",
  }: Props = $props();

  let scrollTop = $state(0);
  let viewportHeight = $state(480);

  const overscan = 8;
  const totalHeight = $derived(rows.length * rowHeight);
  const startIndex = $derived(Math.max(0, Math.floor(scrollTop / rowHeight) - overscan));
  const endIndex = $derived(
    Math.min(rows.length, Math.ceil((scrollTop + viewportHeight) / rowHeight) + overscan),
  );
  const visibleRows = $derived(rows.slice(startIndex, endIndex));
  const offsetY = $derived(startIndex * rowHeight);
</script>

<div class="harbor-grid-wrap">
  {#if toolbar}
    <div class="grid-toolbar">
      {@render toolbar()}
    </div>
  {/if}

  <div
    class="grid-viewport"
    bind:clientHeight={viewportHeight}
    onscroll={(e) => {
      scrollTop = (e.currentTarget as HTMLDivElement).scrollTop;
    }}
  >
    <table class="harbor-grid">
      <thead>
        <tr>
          {#each columns as col (col.key)}
            <th
              style:width={col.width}
              style:text-align={col.align ?? (col.numeric ? "right" : "left")}
            >
              {col.title}
            </th>
          {/each}
          {#if actions}
            <th style:width={actionsWidth}>{actionsTitle}</th>
          {/if}
        </tr>
      </thead>
      <tbody>
        {#if rows.length === 0}
          <tr>
            <td class="grid-empty" colspan={columns.length + (actions ? 1 : 0)}>
              {loading ? "..." : emptyText}
            </td>
          </tr>
        {:else}
          {#if offsetY > 0}
            <tr aria-hidden="true" style:height="{offsetY}px"><td colspan={columns.length + (actions ? 1 : 0)}></td></tr>
          {/if}
          {#each visibleRows as row (rowKey(row))}
            <tr style:height="{rowHeight}px">
              {#each columns as col (col.key)}
                <td
                  class={{ "tabular-nums": Boolean(col.numeric) }}
                  style:text-align={col.align ?? (col.numeric ? "right" : "left")}
                >
                  {col.render ? col.render(row) : String((row as Record<string, unknown>)[col.key] ?? "")}
                </td>
              {/each}
              {#if actions}
                <td>
                  <div class="table-row-actions">
                    {@render actions(row)}
                  </div>
                </td>
              {/if}
            </tr>
          {/each}
          {#if totalHeight - endIndex * rowHeight > 0}
            <tr aria-hidden="true" style:height="{totalHeight - endIndex * rowHeight}px">
              <td colspan={columns.length + (actions ? 1 : 0)}></td>
            </tr>
          {/if}
        {/if}
      </tbody>
    </table>
  </div>
</div>

<style>
  .harbor-grid-wrap {
    display: flex;
    flex-direction: column;
    width: 100%;
    height: 100%;
    min-height: 0;
    background: var(--surface);
    border: 1px solid var(--border);
    border-radius: 6px;
    overflow: hidden;
  }

  .grid-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    min-height: 44px;
    padding: 6px 12px;
    border-bottom: 1px solid var(--border);
    background: var(--surface-muted);
    flex: none;
  }

  .grid-viewport {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }

  .harbor-grid {
    width: 100%;
    border-collapse: collapse;
    table-layout: fixed;
    font-size: 13px;
  }

  .harbor-grid thead th {
    position: sticky;
    top: 0;
    z-index: 2;
    height: 36px;
    padding: 0 12px;
    font-weight: 600;
    color: var(--text-muted);
    background: var(--surface-muted);
    border-bottom: 1px solid var(--border);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .harbor-grid tbody td {
    padding: 0 12px;
    border-bottom: 1px solid var(--border);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
    color: var(--text);
  }

  .harbor-grid tbody tr:hover td {
    background: var(--accent-subtle);
  }

  .grid-empty {
    padding: 40px 16px !important;
    text-align: center;
    color: var(--text-subtle) !important;
  }
</style>
