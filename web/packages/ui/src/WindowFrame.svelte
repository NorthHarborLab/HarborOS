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

  export interface WindowBounds {
    readonly x: number;
    readonly y: number;
    readonly width: number;
    readonly height: number;
  }
</script>

<script lang="ts">
  import gsap from "gsap";
  import { untrack, type Snippet } from "svelte";
  import { Maximize2, Minimize2, Minus, Pin, PinOff, X } from "@lucide/svelte";
  import AppIcon from "./AppIcon.svelte";
  import { animateWindowFlip, getEffectiveMotionLevel, scaledDuration } from "./motion";
  import { harborEnv } from "@harbor/app-sdk/svelte";

  type ResizeEdge = "n" | "s" | "e" | "w" | "ne" | "nw" | "se" | "sw";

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
    pinned?: boolean;
    snapZone: SnapZone;
    taskbarHeight?: number;
    onfocus: () => void;
    onclose: () => void;
    onminimize: () => void;
    ontogglepin?: () => void;
    onsnap: (zone: SnapZone) => void;
    onmove: (x: number, y: number) => void;
    onresize: (width: number, height: number, x?: number, y?: number) => void;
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
    pinned = false,
    snapZone,
    taskbarHeight = 48,
    onfocus,
    onclose,
    onminimize,
    ontogglepin,
    onsnap,
    onmove,
    onresize,
    onsnappreview,
    children,
  }: Props = $props();

  let frameEl = $state<HTMLElement | null>(null);
  let dragging = $state(false);
  let resizing = $state(false);
  let snapPickerOpen = $state(false);
  let closing = $state(false);
  let snapHoverTimer: ReturnType<typeof setTimeout> | undefined;
  let lastSnapZone: SnapZone = untrack(() => snapZone);
  let lastMinimized: boolean = untrack(() => minimized);
  let prevRect: WindowBounds | null = null;

  const en = $derived(harborEnv.locale === "en-US");

  function computeZoneRect(zone: SnapZone): WindowBounds {
    const vw = typeof window !== "undefined" ? window.innerWidth : 1280;
    const vh = (typeof window !== "undefined" ? window.innerHeight : 800) - taskbarHeight;
    if (zone === "maximized") return { x: 0, y: 0, width: vw, height: vh };
    if (zone === "left") return { x: 0, y: 0, width: vw / 2, height: vh };
    if (zone === "right") return { x: vw / 2, y: 0, width: vw / 2, height: vh };
    if (zone === "top-left") return { x: 0, y: 0, width: vw / 2, height: vh / 2 };
    if (zone === "top-right") return { x: vw / 2, y: 0, width: vw / 2, height: vh / 2 };
    if (zone === "bottom-left") return { x: 0, y: vh / 2, width: vw / 2, height: vh / 2 };
    if (zone === "bottom-right") return { x: vw / 2, y: vh / 2, width: vw / 2, height: vh / 2 };
    return { x, y, width, height };
  }

  function snapshotRect(): WindowBounds {
    if (frameEl) {
      const r = frameEl.getBoundingClientRect();
      if (r.width > 0 && r.height > 0) {
        return { x: r.left, y: r.top, width: r.width, height: r.height };
      }
    }
    return computeZoneRect(snapZone);
  }

  // Initial open animation (compositor scale/opacity only; never overwrites CSS left/top!)
  $effect(() => {
    const el = frameEl;
    if (!el) return;
    const level = getEffectiveMotionLevel();
    if (level === "off") return;
    const dur = scaledDuration(0.2, level);
    gsap.fromTo(
      el,
      {
        opacity: 0,
        scale: level === "reduced" ? 0.99 : 0.955,
        y: level === "reduced" ? 0 : 12,
      },
      {
        opacity: 1,
        scale: 1,
        y: 0,
        duration: dur,
        ease: "power3.out",
        clearProps: "transform,opacity",
      },
    );
    return () => {
      gsap.killTweensOf(el);
    };
  });

  // FLIP morph when snapZone changes
  $effect(() => {
    const currentZone = snapZone;
    if (currentZone === lastSnapZone) return;
    const from = prevRect ?? computeZoneRect(lastSnapZone);
    lastSnapZone = currentZone;
    prevRect = null;
    if (frameEl && !dragging && !minimized) {
      const to = computeZoneRect(currentZone);
      requestAnimationFrame(() => {
        animateWindowFlip(frameEl, from, to, 0.22);
      });
    }
  });

  // Restore animation when un-minimized
  $effect(() => {
    const isMin = minimized;
    if (isMin === lastMinimized) return;
    lastMinimized = isMin;
    if (!isMin && frameEl) {
      const level = getEffectiveMotionLevel();
      if (level !== "off") {
        gsap.fromTo(
          frameEl,
          { opacity: 0, scale: level === "reduced" ? 1 : 0.94, y: level === "reduced" ? 0 : 24 },
          {
            opacity: 1,
            scale: 1,
            y: 0,
            duration: scaledDuration(0.18, level),
            ease: "power3.out",
            clearProps: "transform,opacity",
          },
        );
      }
    }
  });

  function applySnap(zone: SnapZone) {
    snapPickerOpen = false;
    prevRect = snapshotRect();
    onsnap(zone);
  }

  function handleMinimize() {
    if (closing) return;
    const el = frameEl;
    const level = getEffectiveMotionLevel();
    if (!el || level === "off") {
      onminimize();
      return;
    }
    gsap.killTweensOf(el);
    gsap.to(el, {
      opacity: 0,
      scale: level === "reduced" ? 1 : 0.9,
      y: level === "reduced" ? 0 : 32,
      duration: scaledDuration(0.15, level),
      ease: "power2.in",
      onComplete: () => {
        gsap.set(el, { clearProps: "transform,opacity" });
        onminimize();
      },
    });
  }

  function handleClose() {
    if (closing) return;
    closing = true;
    const el = frameEl;
    const level = getEffectiveMotionLevel();
    if (!el || level === "off") {
      onclose();
      return;
    }
    gsap.killTweensOf(el);
    gsap.to(el, {
      opacity: 0,
      scale: level === "reduced" ? 1 : 0.94,
      y: level === "reduced" ? 0 : 8,
      duration: scaledDuration(0.14, level),
      ease: "power2.in",
      onComplete: onclose,
    });
  }

  function detectSnapZone(clientX: number, clientY: number): SnapZone {
    const vw = window.innerWidth;
    const vh = window.innerHeight - taskbarHeight;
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
    snapPickerOpen = false;
    onfocus();
    if (frameEl) {
      gsap.killTweensOf(frameEl);
      frameEl.style.transform = "";
      frameEl.style.opacity = "";
    }
    const startX = event.clientX;
    const startY = event.clientY;
    const wasSnapped = snapZone !== "none";
    const originX = wasSnapped ? Math.max(12, event.clientX - Math.min(width, window.innerWidth - 24) / 2) : x;
    const originY = wasSnapped ? Math.max(0, event.clientY - 18) : y;
    let activeSnap: SnapZone = "none";
    let unSnapped = !wasSnapped;
    dragging = true;

    const handleMove = (ev: PointerEvent) => {
      const dx = ev.clientX - startX;
      const dy = ev.clientY - startY;
      if (!unSnapped && (Math.abs(dx) > 6 || Math.abs(dy) > 6)) {
        unSnapped = true;
        lastSnapZone = "none";
        onsnap("none");
      }
      if (unSnapped) {
        const maxH = Math.max(0, window.innerHeight - taskbarHeight - 36);
        onmove(Math.round(originX + dx), Math.max(0, Math.min(maxH, Math.round(originY + dy))));
        activeSnap = detectSnapZone(ev.clientX, ev.clientY);
        onsnappreview?.(activeSnap);
      }
    };

    const handleUp = () => {
      dragging = false;
      onsnappreview?.("none");
      if (activeSnap !== "none") {
        prevRect = snapshotRect();
        onsnap(activeSnap);
      }
      window.removeEventListener("pointermove", handleMove);
      window.removeEventListener("pointerup", handleUp);
    };

    window.addEventListener("pointermove", handleMove);
    window.addEventListener("pointerup", handleUp);
  }

  function startResize(edge: ResizeEdge, event: PointerEvent) {
    if (event.button !== 0 || snapZone !== "none") {
      return;
    }
    event.stopPropagation();
    event.preventDefault();
    onfocus();
    if (frameEl) {
      gsap.killTweensOf(frameEl);
      frameEl.style.transform = "";
    }
    const startX = event.clientX;
    const startY = event.clientY;
    const startLeft = x;
    const startTop = y;
    const startW = width;
    const startH = height;
    resizing = true;

    const handleMove = (ev: PointerEvent) => {
      const dx = ev.clientX - startX;
      const dy = ev.clientY - startY;
      let nextLeft = startLeft;
      let nextTop = startTop;
      let nextW = startW;
      let nextH = startH;

      if (edge.includes("e")) {
        nextW = Math.max(minWidth, startW + dx);
      }
      if (edge.includes("s")) {
        nextH = Math.max(minHeight, startH + dy);
      }
      if (edge.includes("w")) {
        const candidate = Math.max(minWidth, startW - dx);
        nextLeft = startLeft + (startW - candidate);
        nextW = candidate;
      }
      if (edge.includes("n")) {
        const candidate = Math.max(minHeight, startH - dy);
        const clampedTop = Math.max(0, startTop + (startH - candidate));
        nextH = startTop + startH - clampedTop;
        nextTop = clampedTop;
      }

      onresize(Math.round(nextW), Math.round(nextH), Math.round(nextLeft), Math.round(nextTop));
    };

    const handleUp = () => {
      resizing = false;
      window.removeEventListener("pointermove", handleMove);
      window.removeEventListener("pointerup", handleUp);
    };

    window.addEventListener("pointermove", handleMove);
    window.addEventListener("pointerup", handleUp);
  }

  function scheduleSnapPicker() {
    clearTimeout(snapHoverTimer);
    snapHoverTimer = setTimeout(() => {
      snapPickerOpen = true;
    }, 360);
  }

  function hideSnapPickerSoon() {
    clearTimeout(snapHoverTimer);
    snapHoverTimer = setTimeout(() => {
      snapPickerOpen = false;
    }, 220);
  }

  const computedStyle = $derived.by(() => {
    const z = pinned ? zIndex + 5000 : zIndex;
    if (snapZone === "maximized") {
      return `left: 0px; top: 0px; width: 100vw; height: calc(100vh - ${taskbarHeight}px); z-index: ${z}; border-radius: 0;`;
    }
    if (snapZone === "left") {
      return `left: 0px; top: 0px; width: 50vw; height: calc(100vh - ${taskbarHeight}px); z-index: ${z}; border-radius: 0;`;
    }
    if (snapZone === "right") {
      return `left: 50vw; top: 0px; width: 50vw; height: calc(100vh - ${taskbarHeight}px); z-index: ${z}; border-radius: 0;`;
    }
    if (snapZone === "top-left") {
      return `left: 0px; top: 0px; width: 50vw; height: calc((100vh - ${taskbarHeight}px) / 2); z-index: ${z}; border-radius: 0;`;
    }
    if (snapZone === "top-right") {
      return `left: 50vw; top: 0px; width: 50vw; height: calc((100vh - ${taskbarHeight}px) / 2); z-index: ${z}; border-radius: 0;`;
    }
    if (snapZone === "bottom-left") {
      return `left: 0px; top: calc((100vh - ${taskbarHeight}px) / 2); width: 50vw; height: calc((100vh - ${taskbarHeight}px) / 2); z-index: ${z}; border-radius: 0;`;
    }
    if (snapZone === "bottom-right") {
      return `left: 50vw; top: calc((100vh - ${taskbarHeight}px) / 2); width: 50vw; height: calc((100vh - ${taskbarHeight}px) / 2); z-index: ${z}; border-radius: 0;`;
    }
    return `left: ${Math.round(x)}px; top: ${Math.round(y)}px; width: ${Math.round(width)}px; height: ${Math.round(height)}px; z-index: ${z};`;
  });

  const resizeEdges: readonly ResizeEdge[] = ["n", "s", "e", "w", "ne", "nw", "se", "sw"];
</script>

<section
  bind:this={frameEl}
  class={["window-frame", { focused, unfocused: !focused, minimized, interacting: dragging || resizing }]}
  style={computedStyle}
  aria-label={title}
  onpointerdown={onfocus}
>
  <header
    class="window-titlebar"
    role="toolbar"
    tabindex="-1"
    onpointerdown={startDrag}
    ondblclick={(ev) => {
      if ((ev.target as HTMLElement).closest(".win-controls")) return;
      applySnap(snapZone === "maximized" ? "none" : "maximized");
    }}
  >
    <div class="window-identity">
      <AppIcon {icon} size={16} />
      <span class="window-title">{title}</span>
    </div>

    <div class="win-controls">
      {#if ontogglepin}
        <button
          type="button"
          class={["ctrl-btn", { active: pinned }]}
          onclick={ontogglepin}
          aria-label={en ? (pinned ? "Unpin window" : "Keep on top") : (pinned ? "取消置顶" : "窗口置顶")}
          title={en ? (pinned ? "Unpin window" : "Keep on top") : (pinned ? "取消置顶" : "窗口置顶")}
        >
          {#if pinned}
            <PinOff size={13} />
          {:else}
            <Pin size={13} />
          {/if}
        </button>
      {/if}

      <button
        type="button"
        class="ctrl-btn"
        onclick={handleMinimize}
        aria-label={en ? "Minimize" : "最小化"}
        title={en ? "Minimize" : "最小化"}
      >
        <Minus size={14} />
      </button>

      <div
        class="snap-anchor"
        role="presentation"
        onmouseenter={scheduleSnapPicker}
        onmouseleave={hideSnapPickerSoon}
      >
        <button
          type="button"
          class="ctrl-btn"
          onclick={() => applySnap(snapZone === "maximized" ? "none" : "maximized")}
          aria-label={en ? (snapZone === "maximized" ? "Restore" : "Maximize") : (snapZone === "maximized" ? "还原" : "最大化")}
          title={en ? (snapZone === "maximized" ? "Restore" : "Maximize") : (snapZone === "maximized" ? "还原" : "最大化")}
        >
          {#if snapZone === "maximized"}
            <Minimize2 size={13} />
          {:else}
            <Maximize2 size={13} />
          {/if}
        </button>

        {#if snapPickerOpen}
          <div class="snap-popover acrylic" role="menu" aria-label={en ? "Snap layouts" : "贴靠布局"}>
            <div class="snap-group">
              <button type="button" class="snap-cell" onclick={() => applySnap("left")} aria-label="Left half" title={en ? "Left half" : "左半屏"}></button>
              <button type="button" class="snap-cell" onclick={() => applySnap("right")} aria-label="Right half" title={en ? "Right half" : "右半屏"}></button>
            </div>
            <div class="snap-group snap-quad">
              <button type="button" class="snap-cell" onclick={() => applySnap("top-left")} aria-label="Top left" title={en ? "Top left" : "左上角"}></button>
              <button type="button" class="snap-cell" onclick={() => applySnap("top-right")} aria-label="Top right" title={en ? "Top right" : "右上角"}></button>
              <button type="button" class="snap-cell" onclick={() => applySnap("bottom-left")} aria-label="Bottom left" title={en ? "Bottom left" : "左下角"}></button>
              <button type="button" class="snap-cell" onclick={() => applySnap("bottom-right")} aria-label="Bottom right" title={en ? "Bottom right" : "右下角"}></button>
            </div>
            <div class="snap-group snap-single">
              <button type="button" class="snap-cell" onclick={() => applySnap("maximized")} aria-label="Maximize" title={en ? "Maximize" : "最大化"}></button>
            </div>
          </div>
        {/if}
      </div>

      <button
        type="button"
        class="ctrl-btn close"
        onclick={handleClose}
        aria-label={en ? "Close" : "关闭"}
        title={en ? "Close" : "关闭"}
      >
        <X size={15} />
      </button>
    </div>
  </header>

  <div class="window-content">
    {@render children()}
    {#if dragging || resizing}
      <div class="interaction-shield" aria-hidden="true"></div>
    {/if}
  </div>

  {#if snapZone === "none"}
    {#each resizeEdges as edge (edge)}
      <div
        class={`resize-handle edge-${edge}`}
        role="presentation"
        onpointerdown={(ev) => startResize(edge, ev)}
      ></div>
    {/each}
  {/if}
</section>

<style>
  .window-frame {
    position: fixed;
    display: flex;
    flex-direction: column;
    background: var(--canvas);
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-soft);
    overflow: hidden;
    contain: layout style;
  }

  .window-frame.focused {
    box-shadow: var(--shadow-elevated);
    border-color: var(--accent-border);
  }

  .window-frame.interacting {
    user-select: none;
    will-change: left, top, width, height;
  }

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
    font-weight: 500;
    color: var(--text-strong);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .win-controls {
    display: flex;
    align-items: stretch;
    height: 100%;
  }

  .snap-anchor {
    position: relative;
    display: flex;
  }

  .ctrl-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 44px;
    height: 100%;
    padding: 0;
    background: transparent;
    border: none;
    color: var(--text);
    cursor: pointer;
    transition: background-color 100ms ease, color 100ms ease;
  }

  .ctrl-btn:hover {
    background: var(--control-hover);
  }

  .ctrl-btn:active {
    background: var(--control-active);
  }

  .ctrl-btn.active {
    color: var(--accent);
    background: var(--accent-subtle);
  }

  .ctrl-btn.close:hover {
    background: #c42b1c;
    color: #ffffff;
  }

  .snap-popover {
    position: absolute;
    top: calc(100% + 4px);
    right: 0;
    z-index: 50;
    display: flex;
    gap: 8px;
    padding: 8px;
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
  }

  .snap-group {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 3px;
    width: 62px;
    height: 40px;
  }

  .snap-quad {
    grid-template-rows: 1fr 1fr;
  }

  .snap-single {
    grid-template-columns: 1fr;
    width: 44px;
  }

  .snap-cell {
    background: var(--surface-subtle);
    border: 1px solid var(--border-strong);
    border-radius: 3px;
    cursor: pointer;
    padding: 0;
  }

  .snap-cell:hover {
    background: var(--accent-soft);
    border-color: var(--accent);
  }

  .window-content {
    position: relative;
    flex: 1;
    min-height: 0;
    min-width: 0;
    overflow: hidden;
  }

  .interaction-shield {
    position: absolute;
    inset: 0;
    z-index: 100;
    background: transparent;
  }

  .resize-handle {
    position: absolute;
    z-index: 30;
  }

  .edge-n { top: -3px; left: 8px; right: 8px; height: 6px; cursor: ns-resize; }
  .edge-s { bottom: -3px; left: 8px; right: 8px; height: 6px; cursor: ns-resize; }
  .edge-e { right: -3px; top: 8px; bottom: 8px; width: 6px; cursor: ew-resize; }
  .edge-w { left: -3px; top: 8px; bottom: 8px; width: 6px; cursor: ew-resize; }
  .edge-ne { top: -4px; right: -4px; width: 12px; height: 12px; cursor: nesw-resize; }
  .edge-nw { top: -4px; left: -4px; width: 12px; height: 12px; cursor: nwse-resize; }
  .edge-se { bottom: -4px; right: -4px; width: 14px; height: 14px; cursor: nwse-resize; }
  .edge-sw { bottom: -4px; left: -4px; width: 12px; height: 12px; cursor: nesw-resize; }
</style>
