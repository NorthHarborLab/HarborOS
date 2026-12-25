<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, FormModal } from "@harbor/ui";
  import { Monitor } from "@lucide/svelte";
  import {
    GRID_LIMITS,
    GRID_PRESETS,
    gridMinimum,
    type GridSettings,
  } from "./gridSettings";

  interface Props {
    open: boolean;
    resolution: string;
    background: string;
    value: GridSettings;
    onsave: (grid: GridSettings) => void;
    onclose: () => void;
  }

  let { open, resolution, background, value, onsave, onclose }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");

  let draft = $state<GridSettings>({ iconSize: 44, cellWidth: 96, cellHeight: 98 });
  let baseSpacing = $state<GridSettings>({ iconSize: 44, cellWidth: 96, cellHeight: 98 });

  $effect(() => {
    if (open) {
      draft = { ...value };
      baseSpacing = { ...value };
    }
  });

  const minBounds = $derived(gridMinimum(draft.iconSize));
  const examples = $derived([
    { icon: "lucide:folder-open", name: en ? "Files" : "文件" },
    { icon: "lucide:terminal", name: en ? "Terminal" : "终端" },
    { icon: "lucide:settings", name: en ? "Settings" : "设置" },
  ]);

  function applyPreset(grid: GridSettings) {
    draft = { ...grid };
    baseSpacing = { ...grid };
  }

  function isPreset(grid: GridSettings): boolean {
    return (
      draft.iconSize === grid.iconSize &&
      draft.cellWidth === grid.cellWidth &&
      draft.cellHeight === grid.cellHeight
    );
  }

  function handleIconSize(next: number) {
    const delta = next - baseSpacing.iconSize;
    const min = gridMinimum(next);
    draft = {
      iconSize: next,
      cellWidth: Math.max(min.cellWidth, Math.min(GRID_LIMITS.cellWidth[1], baseSpacing.cellWidth + delta)),
      cellHeight: Math.max(min.cellHeight, Math.min(GRID_LIMITS.cellHeight[1], baseSpacing.cellHeight + delta)),
    };
  }
</script>

<FormModal
  {open}
  title={en ? "Icon & Grid Size" : "图标和网格"}
  maximizable={false}
  confirmLabel={en ? "Apply" : "应用"}
  cancelLabel={en ? "Cancel" : "取消"}
  {onclose}
  onconfirm={() => onsave({ ...draft })}
>
  <div class="grid-editor">
    <div class="screen-row tabular-nums">
      <Monitor size={15} />
      <span>{en ? "Screen" : "当前屏幕"} {resolution.replace("x", " × ")}</span>
    </div>

    <div class="preview-stage" style={`background: ${background};`}>
      {#each examples as item (item.icon)}
        <div
          class="sample-cell"
          style={`width: ${draft.cellWidth}px; height: ${draft.cellHeight}px;`}
        >
          <div
            class="sample-icon"
            style={`width: ${draft.iconSize}px; height: ${draft.iconSize}px; border-radius: ${Math.round(draft.iconSize * 0.22)}px;`}
          >
            <AppIcon icon={item.icon} size={Math.round((draft.iconSize * 0.56) / 2) * 2} />
          </div>
          <span class="sample-label">{item.name}</span>
        </div>
      {/each}
    </div>

    <div class="preset-row">
      {#each GRID_PRESETS as preset (preset.id)}
        <button
          type="button"
          class={["button", { primary: isPreset(preset.grid) }]}
          onclick={() => applyPreset(preset.grid)}
        >
          {en ? preset.labelEn : preset.labelZh}
        </button>
      {/each}
    </div>

    <div class="sliders">
      <label>
        <span>{en ? "Icon size" : "图标大小"}</span>
        <input
          type="range"
          min={GRID_LIMITS.iconSize[0]}
          max={GRID_LIMITS.iconSize[1]}
          value={draft.iconSize}
          oninput={(e) => handleIconSize((e.currentTarget as HTMLInputElement).valueAsNumber)}
        />
        <b class="tabular-nums">{draft.iconSize} px</b>
      </label>

      <label>
        <span>{en ? "Cell width" : "网格宽度"}</span>
        <input
          type="range"
          min={minBounds.cellWidth}
          max={GRID_LIMITS.cellWidth[1]}
          value={draft.cellWidth}
          oninput={(e) => {
            const val = (e.currentTarget as HTMLInputElement).valueAsNumber;
            draft = { ...draft, cellWidth: val };
            baseSpacing = { ...draft };
          }}
        />
        <b class="tabular-nums">{draft.cellWidth} px</b>
      </label>

      <label>
        <span>{en ? "Cell height" : "网格高度"}</span>
        <input
          type="range"
          min={minBounds.cellHeight}
          max={GRID_LIMITS.cellHeight[1]}
          value={draft.cellHeight}
          oninput={(e) => {
            const val = (e.currentTarget as HTMLInputElement).valueAsNumber;
            draft = { ...draft, cellHeight: val };
            baseSpacing = { ...draft };
          }}
        />
        <b class="tabular-nums">{draft.cellHeight} px</b>
      </label>
    </div>

    <p class="hint">
      {en
        ? "Saved per screen resolution in browser cache and synced in real time to the server."
        : "按屏幕分辨率独立保存至浏览器 SQLite 缓存，并实时双写到服务器。"}
    </p>
  </div>
</FormModal>

<style>
  .grid-editor {
    display: grid;
    gap: 14px;
    min-width: min(440px, 80vw);
  }

  .screen-row {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: 13px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .preview-stage {
    display: flex;
    align-items: center;
    justify-content: center;
    height: 172px;
    border-radius: 8px;
    border: 1px solid var(--border-strong);
    overflow: hidden;
  }

  .sample-cell {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 6px;
    outline: 1px dashed rgb(255 255 255 / 38%);
    outline-offset: -1px;
  }

  .sample-icon {
    display: flex;
    align-items: center;
    justify-content: center;
    background: rgb(255 255 255 / 16%);
    color: #fff;
    backdrop-filter: blur(8px);
  }

  .sample-label {
    font-size: 12px;
    color: #fff;
    text-shadow: 0 1px 3px rgb(0 0 0 / 70%);
  }

  .preset-row {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 8px;
  }

  .sliders {
    display: grid;
    gap: 10px;
  }

  .sliders label {
    display: grid;
    grid-template-columns: 80px minmax(0, 1fr) 56px;
    align-items: center;
    gap: 10px;
    font-size: 13px;
  }

  .sliders input[type="range"] {
    min-height: auto;
    padding: 0;
    border: none;
    background: transparent;
    accent-color: var(--accent);
  }

  .sliders b {
    text-align: right;
    font-weight: 500;
    font-size: 12px;
    color: var(--text-muted);
  }

  .hint {
    margin: 0;
    font-size: 12px;
    color: var(--text-muted);
  }
</style>
