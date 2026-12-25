<script module lang="ts">
  export type SnapZone =
    | "none"
    | "maximized"
    | "left"
    | "right"
    | "top-left"
    | "top-right"
    | "bottom-left"
    | "bottom-right";
</script>

<script lang="ts">
  import type { Snippet } from "svelte";
  import { Maximize2, Minimize2, Minus, X } from "@lucide/svelte";
  import AppIcon from "./AppIcon.svelte";
  import { fluentEnter } from "./motion";

  interface Props {
    title: string;
    icon: string;
    x: number;
    y: number;
    width: number;
    height: number;
    minWidth?: number;
    minHeight?: number;
    zIndex: number;
    focused: boolean;
    minimized: boolean;
    snapZone: SnapZone;
    onfocus: () => void;
    onclose: () => void;
    onminimize: () => void;
    onsnap: (zone: SnapZone) => void;
    onmove: (x: number, y: number) => void;
    onresize: (width: number, height: number) => void;
    onsnappreview?: (zone: SnapZone) => void;
    children: Snippet;
  }

  let {
    title,
    icon,
    x,
    y,
    width,
    height,
    minWidth = 360,
    minHeight = 280,
    zIndex,
    focused,
    minimized,
    snapZone,
    onfocus,
    onclose,
    onminimize,
    onsnap,
    onmove,
    onresize,
    onsnappreview,
    children,
  }: Props = $props();

  let dragging = $state(false);

  function detectSnapZone(clientX: number, clientY: number): SnapZone {
    const vw = window.innerWidth;
    const vh = window.innerHeight - 48; // Subtract taskbar height
    const edge = 20;
    const corner = 120;

    if (clientX <= edge && clientY <= corner) return "top-left";
    if (clientX >= vw - edge && clientY <= corner) return "top-right";
    if (clientX <= edge && clientY >= vh - corner) return "bottom-left";
    if (clientX >= vw - edge && clientY >= vh - corner) return "bottom-right";
    if (clientY <= 8) return "maximized";
    if (clientX <= edge) return "left";
    if (clientX >= vw - edge) return "right";
    return "none";
  }

  function startDrag(event: PointerEvent) {
    if (event.button !== 0 || (event.target as HTMLElement).closest(".win-controls")) {
      return;
    }
    onfocus();
    const startX = event.clientX;
    const startY = event.clientY;
    const originX = snapZone !== "none" ? Math.max(24, event.clientX - width / 2) : x;
    const originY = snapZone !== "none" ? Math.max(0, event.clientY - 18) : y;
    let activeSnap: SnapZone = "none";
    dragging = true;

    const handleMove = (ev: PointerEvent) => {
      const dx = ev.clientX - startX;
      const dy = ev.clientY - startY;
      if (snapZone !== "none" && (Math.abs(dx) > 6 || Math.abs(dy) > 6)) {
        onsnap("none");
      }
      onmove(originX + dx, Math.max(0, originY + dy));
      activeSnap = detectSnapZone(ev.clientX, ev.clientY);
      onsnappreview?.(activeSnap);
    };

    const handleUp = () => {
      dragging = false;
      onsnappreview?.("none");
      if (activeSnap !== "none") {
        onsnap(activeSnap);
      }
      window.removeEventListener("pointermove", handleMove);
      window.removeEventListener("pointerup", handleUp);
    };

    window.addEventListener("pointermove", handleMove);
    window.addEventListener("pointerup", handleUp);
  }

  function startResize(event: PointerEvent) {
    if (event.button !== 0 || snapZone !== "none") {
      return;
    }
    event.stopPropagation();
    onfocus();
    const startX = event.clientX;
    const startY = event.clientY;
    const startW = width;
    const startH = height;

    const handleMove = (ev: PointerEvent) => {
      onresize(
        Math.max(minWidth, startW + (ev.clientX - startX)),
        Math.max(minHeight, startH + (ev.clientY - startY)),
      );
    };

    const handleUp = () => {
      window.removeEventListener("pointermove", handleMove);
      window.removeEventListener("pointerup", handleUp);
    };

    window.addEventListener("pointermove", handleMove);
    window.addEventListener("pointerup", handleUp);
  }

  const computedStyle = $derived.by(() => {
    if (snapZone === "maximized") return `inset: 0 0 48px 0; z-index: ${zIndex}; border-radius: 0;`;
    if (snapZone === "left") return `top: 0; left: 0; width: 50%; height: calc(100vh - 48px); z-index: ${zIndex}; border-radius: 0;`;
    if (snapZone === "right") return `top: 0; left: 50%; width: 50%; height: calc(100vh - 48px); z-index: ${zIndex}; border-radius: 0;`;
    if (snapZone === "top-left") return `top: 0; left: 0; width: 50%; height: calc((100vh - 48px) / 2); z-index: ${zIndex}; border-radius: 0;`;
    if (snapZone === "top-right") return `top: 0; left: 50%; width: 50%; height: calc((100vh - 48px) / 2); z-index: ${zIndex}; border-radius: 0;`;
    if (snapZone === "bottom-left") return `top: calc((100vh - 48px) / 2); left: 0; width: 50%; height: calc((100vh - 48px) / 2); z-index: ${zIndex}; border-radius: 0;`;
    if (snapZone === "bottom-right") return `top: calc((100vh - 48px) / 2); left: 50%; width: 50%; height: calc((100vh - 48px) / 2); z-index: ${zIndex}; border-radius: 0;`;
    return `transform: translate3d(${Math.round(x)}px, ${Math.round(y)}px, 0); width: ${Math.round(width)}px; height: ${Math.round(height)}px; z-index: ${zIndex};`;
  });
</script>

<section
  class={["window-frame", { focused, unfocused: !focused, minimized, dragging }]}
  style={computedStyle}
  aria-label={title}
  onpointerdown={onfocus}
  {@attach fluentEnter({ y: 10, scale: 0.985, duration: 0.18 })}
>
  <header
    class="window-titlebar"
    role="toolbar"
    tabindex="-1"
    onpointerdown={startDrag}
    ondblclick={() => onsnap(snapZone === "maximized" ? "none" : "maximized")}
  >
    <div class="window-identity">
      <AppIcon {icon} size={16} />
      <span class="window-title">{title}</span>
    </div>

    <div class="win-controls">
      <button type="button" class="ctrl-btn" onclick={onminimize} aria-label="Minimize">
        <Minus size={14} />
      </button>
      <button
        type="button"
        class="ctrl-btn"
        onclick={() => onsnap(snapZone === "maximized" ? "none" : "maximized")}
        aria-label="Maximize"
      >
        {#if snapZone === "maximized"}
          <Minimize2 size={14} />
        {:else}
          <Maximize2 size={14} />
        {/if}
      </button>
      <button type="button" class="ctrl-btn close" onclick={onclose} aria-label="Close">
        <X size={16} />
      </button>
    </div>
  </header>

  <div class="window-content">
    {@render children()}
  </div>

  {#if snapZone === "none"}
    <div class="resize-handle" role="presentation" onpointerdown={startResize}></div>
  {/if}
</section>

<style>
  .window-frame {
    position: fixed;
    top: 0;
    left: 0;
    display: flex;
    flex-direction: column;
    background: var(--canvas);
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-soft);
    overflow: hidden;
    will-change: transform;
  }

  .window-frame.focused {
    box-shadow: var(--shadow-elevated);
    border-color: var(--accent-border);
  }

  /* Freeze layout/paint invalidations for background windows to protect 60/120fps in Chromium */
  .window-frame.unfocused .window-content {
    contain: layout paint style;
  }

  .window-frame.minimized {
    display: none;
  }

  .window-titlebar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 36px;
    padding-left: 12px;
    background: var(--surface-muted);
    border-bottom: 1px solid var(--border);
    user-select: none;
    flex: none;
  }

  .window-identity {
    display: flex;
    align-items: center;
    gap: 8px;
    min-width: 0;
  }

  .window-title {
    font-size: 13px;
    font-weight: 600;
    color: var(--text-strong);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .win-controls {
    display: flex;
    align-items: stretch;
    height: 100%;
  }

  .ctrl-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 44px;
    height: 100%;
    background: transparent;
    border: none;
    color: var(--text);
    cursor: pointer;
  }

  .ctrl-btn:hover {
    background: var(--control-hover);
  }

  .ctrl-btn:active {
    background: var(--control-active);
  }

  .ctrl-btn.close:hover {
    background: #c42b1c;
    color: #ffffff;
  }

  .window-content {
    position: relative;
    flex: 1;
    min-height: 0;
    overflow: hidden;
    background: var(--surface);
  }

  .window-frame.dragging .window-content {
    pointer-events: none;
  }

  .resize-handle {
    position: absolute;
    right: 0;
    bottom: 0;
    width: 14px;
    height: 14px;
    cursor: nwse-resize;
  }
</style>
