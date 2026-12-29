<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { gsap } from "gsap";
import { Pin, PinOff, ShieldAlert, X } from "lucide-vue-next";
import { getShellLabels } from "../features/settings/i18n";
import { getGovernanceLabels } from "../features/governance/i18n";
import { useMotion } from "@desktop/ui/useMotion";
import type { DesktopCompanionState, DesktopPresenceSnapshot } from "@desktop/contracts";
import type {
  CompanionProposalDecision,
  CompanionProposalDto,
} from "../features/companion/types";

interface PhotoPreviewItem {
  id: string;
  title: string;
  thumbnailUrl: string;
  takenAt?: string;
}

interface DiffReceiptPayload {
  cardType: "diff";
  title?: string;
  workspaceId?: string;
  baseCommit?: string;
  changedFilesCount?: number;
  insertions?: number;
  deletions?: number;
  diffStat?: string;
  sandboxVerified?: boolean;
}

interface PhotosCardPayload {
  cardType: "photos";
  items: PhotoPreviewItem[];
}

export interface OverlayReferenceChip {
  id: string;
  kind: "file" | "window" | "text";
  label: string;
  path?: string;
}

const props = defineProps<{
  open: boolean;
  pinned: boolean;
  title?: string;
  locale?: string;
  companionState?: DesktopCompanionState;
  presence?: DesktopPresenceSnapshot;
  proposals?: CompanionProposalDto[];
  pendingGovernanceCount?: number;
}>();

const emit = defineEmits<{
  "update:open": [value: boolean];
  "update:pinned": [value: boolean];
  close: [];
  "open-governance": [];
  "decide-proposal": [proposalId: string, decision: CompanionProposalDecision];
  "arrange-proposal": [proposal: CompanionProposalDto];
  "attach-references": [references: OverlayReferenceChip[]];
}>();

const isDragOver = ref(false);
const attachedRefs = ref<OverlayReferenceChip[]>([]);

function isSafePreviewUrl(raw: unknown): raw is string {
  return (
    typeof raw === "string" &&
    (raw.startsWith("/api/") || raw.startsWith("/packages/")) &&
    !raw.includes("..")
  );
}

function parseRichCard(
  proposal: CompanionProposalDto,
): PhotosCardPayload | DiffReceiptPayload | null {
  if (!proposal.actionPayloadJson) return null;
  try {
    const parsed = JSON.parse(proposal.actionPayloadJson) as Record<string, unknown>;
    if (parsed.cardType === "photos" && Array.isArray(parsed.items)) {
      const items: PhotoPreviewItem[] = [];
      for (const entry of parsed.items) {
        if (!entry || typeof entry !== "object") continue;
        const obj = entry as Record<string, unknown>;
        if (!isSafePreviewUrl(obj.thumbnailUrl)) continue;
        items.push({
          id: typeof obj.id === "string" ? obj.id : obj.thumbnailUrl,
          title: typeof obj.title === "string" ? obj.title : "",
          thumbnailUrl: obj.thumbnailUrl,
          takenAt: typeof obj.takenAt === "string" ? obj.takenAt : undefined,
        });
        if (items.length >= 6) break;
      }
      return items.length > 0 ? { cardType: "photos", items } : null;
    }
    if (parsed.cardType === "diff") {
      return {
        cardType: "diff",
        title: typeof parsed.title === "string" ? parsed.title : undefined,
        workspaceId: typeof parsed.workspaceId === "string" ? parsed.workspaceId : undefined,
        baseCommit: typeof parsed.baseCommit === "string" ? parsed.baseCommit : undefined,
        changedFilesCount:
          typeof parsed.changedFilesCount === "number" ? parsed.changedFilesCount : undefined,
        insertions: typeof parsed.insertions === "number" ? parsed.insertions : undefined,
        deletions: typeof parsed.deletions === "number" ? parsed.deletions : undefined,
        diffStat: typeof parsed.diffStat === "string" ? parsed.diffStat : undefined,
        sandboxVerified: parsed.sandboxVerified === true,
      };
    }
    return null;
  } catch {
    return null;
  }
}

function onDragOver(event: DragEvent) {
  event.preventDefault();
  isDragOver.value = true;
}

function onDragLeave() {
  isDragOver.value = false;
}

function onDrop(event: DragEvent) {
  event.preventDefault();
  isDragOver.value = false;
  const dt = event.dataTransfer;
  if (!dt) return;
  const added: OverlayReferenceChip[] = [];
  const rawHarbor = dt.getData("application/x-harbor-ref");
  if (rawHarbor) {
    try {
      const parsed = JSON.parse(rawHarbor) as Record<string, unknown>;
      const kind =
        parsed.kind === "file" || parsed.kind === "window" || parsed.kind === "text"
          ? parsed.kind
          : "text";
      const label = typeof parsed.label === "string" ? parsed.label.trim() : "";
      if (label) {
        added.push({
          id: typeof parsed.id === "string" ? parsed.id : `${kind}:${label}`,
          kind,
          label,
          path: typeof parsed.path === "string" ? parsed.path : undefined,
        });
      }
    } catch {
      // Ignore malformed custom drop payloads.
    }
  } else if (dt.files && dt.files.length > 0) {
    for (const file of Array.from(dt.files).slice(0, 5)) {
      added.push({
        id: `file:${file.name}`,
        kind: "file",
        label: file.name,
      });
    }
  } else {
    const text = dt.getData("text/plain").trim();
    if (text) {
      added.push({
        id: `text:${text.slice(0, 32)}`,
        kind: "text",
        label: text.slice(0, 64),
      });
    }
  }
  if (added.length > 0) {
    const next = [...attachedRefs.value];
    for (const chip of added) {
      if (!next.some((existing) => existing.id === chip.id)) {
        next.push(chip);
      }
    }
    attachedRefs.value = next;
    emit("attach-references", next);
  }
}

function removeRefChip(id: string) {
  attachedRefs.value = attachedRefs.value.filter((chip) => chip.id !== id);
  emit("attach-references", attachedRefs.value);
}

const panelRef = ref<HTMLElement>();
const motion = useMotion();
let activeTween: gsap.core.Tween | undefined;

const labels = computed(() => getShellLabels(props.locale));
const govLabels = computed(() => getGovernanceLabels(props.locale));
const presenceLabel = computed(() => props.presence && labels.value.presence[props.presence.state]);

watch(motion.reduced, (reduced) => {
  if (reduced) activeTween?.progress(1);
});

function close() {
  emit("update:open", false);
  emit("close");
}

function togglePin() {
  emit("update:pinned", !props.pinned);
}

function onPointerDown(event: PointerEvent) {
  if (!props.open || props.pinned) return;
  const target = event.target;
  if (!(target instanceof Element)) return;
  if (target.closest(".mica-overlay-host, .companion-capsule")) return;
  close();
}

function onKeyDown(event: KeyboardEvent) {
  if (!props.open || props.pinned) return;
  if (event.key === "Escape") {
    event.preventDefault();
    close();
  }
}

function runEnter(element: Element, done: () => void) {
  activeTween?.kill();
  if (!(element instanceof HTMLElement) || motion.reduced.value) {
    done();
    return;
  }
  element.style.willChange = "transform, opacity";
  const fromVars: gsap.TweenVars = props.pinned
    ? { opacity: 0, x: 24 }
    : { opacity: 0, y: 12, scale: 0.98 };
  const toVars: gsap.TweenVars = {
    opacity: 1,
    x: 0,
    y: 0,
    scale: 1,
    duration: 0.22,
    ease: "power3.out",
    overwrite: true,
    onComplete: () => {
      activeTween = undefined;
      gsap.set(element, { clearProps: "transform,opacity,willChange" });
      done();
    },
  };
  activeTween = gsap.fromTo(element, fromVars, toVars);
}

function runLeave(element: Element, done: () => void) {
  activeTween?.kill();
  if (!(element instanceof HTMLElement) || motion.reduced.value) {
    done();
    return;
  }
  element.style.willChange = "transform, opacity";
  element.style.pointerEvents = "none";
  const toVars: gsap.TweenVars = props.pinned
    ? { opacity: 0, x: 24, duration: 0.16, ease: "power2.in" }
    : { opacity: 0, y: 8, scale: 0.98, duration: 0.16, ease: "power2.in" };
  activeTween = gsap.to(element, {
    ...toVars,
    overwrite: true,
    onComplete: () => {
      activeTween = undefined;
      element.style.pointerEvents = "";
      gsap.set(element, { clearProps: "transform,opacity,willChange" });
      done();
    },
  });
}

function stopTransition(element: Element) {
  activeTween?.kill();
  activeTween = undefined;
  if (element instanceof HTMLElement) {
    element.style.pointerEvents = "";
    gsap.set(element, { clearProps: "transform,opacity,willChange" });
  }
}

watch(
  () => props.pinned,
  () => {
    activeTween?.progress(1);
    if (panelRef.value) {
      gsap.set(panelRef.value, { clearProps: "transform,opacity,willChange" });
    }
  },
);

onMounted(() => {
  if (typeof window !== "undefined") {
    window.addEventListener("pointerdown", onPointerDown, true);
    window.addEventListener("keydown", onKeyDown);
  }
});

onBeforeUnmount(() => {
  activeTween?.progress(1);
  activeTween = undefined;
  if (typeof window !== "undefined") {
    window.removeEventListener("pointerdown", onPointerDown, true);
    window.removeEventListener("keydown", onKeyDown);
  }
});
</script>

<template>
  <Transition
    :css="false"
    @enter="runEnter"
    @leave="runLeave"
    @enter-cancelled="stopTransition"
    @leave-cancelled="stopTransition"
  >
    <aside
      v-if="open"
      ref="panelRef"
      class="mica-overlay-host"
      :class="{ 'is-pinned': pinned, 'is-flyout': !pinned }"
      role="dialog"
      :aria-modal="false"
      :aria-label="title ?? labels.overlay"
      :data-mode="pinned ? 'dock' : 'flyout'"
      data-testid="mica-overlay-host"
    >
      <header class="overlay-header">
        <div class="overlay-heading">
          <strong>{{ title ?? labels.overlay }}</strong>
          <span v-if="presenceLabel" class="presence-chip" :data-presence="presence?.state">
            {{ presenceLabel }}
          </span>
        </div>
        <div class="overlay-actions">
          <button
            type="button"
            class="overlay-icon-btn"
            :class="{ active: pinned }"
            data-testid="overlay-pin-toggle"
            :aria-pressed="pinned"
            :aria-label="pinned ? labels.unpin : labels.pin"
            :title="pinned ? labels.unpin : labels.pin"
            @click="togglePin"
          >
            <PinOff v-if="pinned" :size="14" />
            <Pin v-else :size="14" />
          </button>
          <button
            type="button"
            class="overlay-icon-btn"
            data-testid="overlay-close-btn"
            :aria-label="labels.closeOverlay"
            :title="labels.closeOverlay"
            @click="close"
          >
            <X :size="14" />
          </button>
        </div>
      </header>
      <div class="overlay-body">
        <slot>
          <button
            v-if="pendingGovernanceCount && pendingGovernanceCount > 0"
            type="button"
            class="overlay-gov-shortcut"
            data-testid="overlay-governance-shortcut"
            @click="emit('open-governance')"
          >
            <ShieldAlert :size="14" />
            <span>{{ govLabels.overlayPendingShortcut }}</span>
            <span class="gov-shortcut-badge">{{ pendingGovernanceCount }}</span>
          </button>
          <section class="overlay-status-card">
            <div class="status-row">
              <span class="status-title">{{ labels.assistant }}</span>
              <span class="status-pill">{{
                labels.companion[companionState?.status ?? "quiet"]
              }}</span>
            </div>
            <p class="status-summary">{{ companionState?.summary || labels.overlayHint }}</p>
          </section>
          <section
            v-if="proposals && proposals.length > 0"
            class="overlay-proposals"
            data-testid="overlay-proposals"
          >
            <article
              v-for="proposal in proposals"
              :key="proposal.proposalId"
              class="proposal-card"
              :data-testid="`proposal-card-${proposal.proposalId}`"
            >
              <div class="proposal-head">
                <strong>{{ proposal.title }}</strong>
                <span class="proposal-kind">{{ proposal.kind }}</span>
              </div>
              <p class="proposal-summary">{{ proposal.summary }}</p>
              <div
                v-if="parseRichCard(proposal)?.cardType === 'photos'"
                class="proposal-rich-photos"
                data-testid="proposal-rich-photos"
              >
                <span class="rich-card-label">{{ govLabels.richPhotosTitle }}</span>
                <div class="photo-grid">
                  <figure
                    v-for="photo in (parseRichCard(proposal) as PhotosCardPayload).items"
                    :key="photo.id"
                    class="photo-tile"
                  >
                    <img :src="photo.thumbnailUrl" :alt="photo.title" loading="lazy" />
                  </figure>
                </div>
              </div>
              <div
                v-else-if="parseRichCard(proposal)?.cardType === 'diff'"
                class="proposal-rich-diff"
                data-testid="proposal-rich-diff"
              >
                <div class="rich-diff-head">
                  <span class="rich-card-label">
                    {{ (parseRichCard(proposal) as DiffReceiptPayload).title || govLabels.richDiffTitle }}
                  </span>
                  <span
                    class="rich-diff-badge"
                    :class="(parseRichCard(proposal) as DiffReceiptPayload).sandboxVerified ? 'is-ok' : 'is-warn'"
                  >
                    {{
                      (parseRichCard(proposal) as DiffReceiptPayload).sandboxVerified
                        ? govLabels.richDiffVerified
                        : govLabels.richDiffUnverified
                    }}
                  </span>
                </div>
                <div class="rich-diff-meta">
                  <span v-if="(parseRichCard(proposal) as DiffReceiptPayload).baseCommit">
                    {{ (parseRichCard(proposal) as DiffReceiptPayload).baseCommit?.slice(0, 8) }}
                  </span>
                  <span v-if="typeof (parseRichCard(proposal) as DiffReceiptPayload).changedFilesCount === 'number'">
                    {{ (parseRichCard(proposal) as DiffReceiptPayload).changedFilesCount }}f
                  </span>
                  <span v-if="typeof (parseRichCard(proposal) as DiffReceiptPayload).insertions === 'number'" class="is-add">
                    +{{ (parseRichCard(proposal) as DiffReceiptPayload).insertions }}
                  </span>
                  <span v-if="typeof (parseRichCard(proposal) as DiffReceiptPayload).deletions === 'number'" class="is-del">
                    -{{ (parseRichCard(proposal) as DiffReceiptPayload).deletions }}
                  </span>
                </div>
                <pre v-if="(parseRichCard(proposal) as DiffReceiptPayload).diffStat" class="rich-diff-stat">{{ (parseRichCard(proposal) as DiffReceiptPayload).diffStat }}</pre>
              </div>
              <div class="proposal-actions">
                <button
                  type="button"
                  class="proposal-btn is-primary"
                  :data-testid="`proposal-accept-${proposal.proposalId}`"
                  @click="emit('decide-proposal', proposal.proposalId, 'accept')"
                >
                  {{ govLabels.proposalAccept }}
                </button>
                <button
                  v-if="proposal.choreographyJson"
                  type="button"
                  class="proposal-btn"
                  :data-testid="`proposal-arrange-${proposal.proposalId}`"
                  @click="emit('arrange-proposal', proposal)"
                >
                  {{ govLabels.proposalArrange }}
                </button>
                <button
                  type="button"
                  class="proposal-btn"
                  :data-testid="`proposal-reject-${proposal.proposalId}`"
                  @click="emit('decide-proposal', proposal.proposalId, 'reject')"
                >
                  {{ govLabels.proposalReject }}
                </button>
                <button
                  type="button"
                  class="proposal-btn"
                  :data-testid="`proposal-ground-${proposal.proposalId}`"
                  @click="emit('decide-proposal', proposal.proposalId, 'ground')"
                >
                  {{ govLabels.proposalGround }}
                </button>
              </div>
            </article>
          </section>
          <section
            class="overlay-drop-zone"
            :class="{ 'is-drag-over': isDragOver }"
            data-testid="overlay-drop-zone"
            @dragover="onDragOver"
            @dragleave="onDragLeave"
            @drop="onDrop"
          >
            <span class="drop-zone-label">
              {{ isDragOver ? govLabels.dropZoneActive : govLabels.dropZoneLabel }}
            </span>
            <div v-if="attachedRefs.length > 0" class="ref-chip-list">
              <span
                v-for="chip in attachedRefs"
                :key="chip.id"
                class="ref-chip"
                data-testid="overlay-ref-chip"
              >
                <span class="ref-chip-kind">{{ chip.kind }}</span>
                <span class="ref-chip-label">{{ chip.label }}</span>
                <button
                  type="button"
                  class="ref-chip-remove"
                  :aria-label="govLabels.dropZoneRemove"
                  :data-testid="`overlay-ref-remove-${chip.id}`"
                  @click="removeRefChip(chip.id)"
                >
                  <X :size="10" />
                </button>
              </span>
            </div>
          </section>
        </slot>
      </div>
    </aside>
  </Transition>
</template>

<style scoped>
.mica-overlay-host {
  position: fixed;
  z-index: 9980;
  display: flex;
  flex-direction: column;
  color: var(--text);
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-elevated);
  overflow: hidden;
}
.mica-overlay-host.is-flyout {
  right: 16px;
  bottom: calc(var(--taskbar-height, 40px) + 12px);
  width: min(400px, calc(100vw - 32px));
  max-height: min(560px, calc(100dvh - var(--taskbar-height, 40px) - 36px));
  border-radius: 8px;
}
.mica-overlay-host.is-pinned {
  top: 0;
  right: 0;
  bottom: var(--taskbar-height, 40px);
  width: min(360px, 34vw);
  min-width: 280px;
  border-radius: 0;
  border-top: 0;
  border-right: 0;
  border-bottom: 0;
}
.overlay-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  height: 44px;
  min-height: 44px;
  padding: 0 12px 0 14px;
  border-bottom: 1px solid var(--border);
  background: color-mix(in srgb, var(--surface-muted) 68%, transparent);
}
.overlay-heading {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}
.overlay-heading strong {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-strong);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.presence-chip {
  flex: none;
  padding: 2px 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
  line-height: 16px;
  white-space: nowrap;
  background: var(--neutral-soft);
  color: var(--neutral);
}
.presence-chip[data-presence="active"] {
  background: var(--success-soft);
  color: var(--success);
}
.presence-chip[data-presence="idle"] {
  background: var(--warning-soft);
  color: var(--warning);
}
.presence-chip[data-presence="locked"] {
  background: var(--danger-soft);
  color: var(--danger);
}
.overlay-actions {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex: none;
}
.overlay-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms)
      var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1)),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1));
}
.overlay-icon-btn:hover {
  background: var(--control-hover);
  color: var(--text-strong);
}
.overlay-icon-btn:active {
  background: var(--control-active);
}
.overlay-icon-btn.active {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.overlay-body {
  flex: 1;
  min-height: 0;
  padding: 14px;
  overflow: auto;
}
.overlay-status-card {
  padding: 12px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}
.status-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.status-title {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-strong);
}
.status-pill {
  flex: none;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent-text);
  font-family: var(--font-mono);
  font-size: 11px;
  font-weight: 600;
  white-space: nowrap;
}
.status-summary {
  margin: 8px 0 0;
  font-size: 12px;
  line-height: 1.5;
  color: var(--text-muted);
}
.overlay-gov-shortcut {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  margin-bottom: 10px;
  padding: 8px 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--warning-soft);
  color: var(--warning);
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
}
.gov-shortcut-badge {
  margin-left: auto;
  min-width: 20px;
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--warning);
  color: var(--on-accent);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
  text-align: center;
}
.overlay-proposals {
  display: flex;
  flex-direction: column;
  gap: 10px;
  margin-top: 12px;
}
.proposal-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}
.proposal-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.proposal-head strong {
  font-size: 13px;
  color: var(--text-strong, var(--text));
}
.proposal-kind {
  flex: none;
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--control);
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 10px;
}
.proposal-summary {
  margin: 0;
  font-size: 12px;
  line-height: 1.5;
  color: var(--text-muted);
}
.proposal-actions {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.proposal-btn {
  height: 26px;
  padding: 0 10px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font-size: 11px;
  font-weight: 500;
  cursor: pointer;
}
.proposal-btn.is-primary {
  background: var(--accent);
  color: var(--on-accent);
  border-color: transparent;
}
.proposal-rich-photos,
.proposal-rich-diff {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 8px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-muted);
}
.rich-card-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--text-strong);
}
.photo-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 6px;
}
.photo-tile {
  margin: 0;
  aspect-ratio: 1 / 1;
  overflow: hidden;
  border-radius: 4px;
  border: 1px solid var(--border);
  background: var(--control);
}
.photo-tile img {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: cover;
}
.rich-diff-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}
.rich-diff-badge {
  padding: 1px 6px;
  border-radius: 999px;
  font-size: 10px;
  font-weight: 600;
}
.rich-diff-badge.is-ok {
  background: var(--success-soft);
  color: var(--success);
}
.rich-diff-badge.is-warn {
  background: var(--warning-soft);
  color: var(--warning);
}
.rich-diff-meta {
  display: flex;
  align-items: center;
  gap: 8px;
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-muted);
}
.rich-diff-meta .is-add {
  color: var(--success);
}
.rich-diff-meta .is-del {
  color: var(--danger);
}
.rich-diff-stat {
  margin: 0;
  max-height: 88px;
  overflow: auto;
  font-family: var(--font-mono);
  font-size: 10px;
  line-height: 1.4;
  color: var(--text);
  white-space: pre-wrap;
  word-break: break-all;
}
.overlay-drop-zone {
  margin-top: 12px;
  padding: 10px;
  border: 1px dashed var(--border);
  border-radius: 8px;
  background: var(--surface);
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.overlay-drop-zone.is-drag-over {
  border-color: var(--accent);
  background: var(--accent-soft);
}
.drop-zone-label {
  font-size: 11px;
  color: var(--text-muted);
}
.ref-chip-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
.ref-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 6px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--control);
  color: var(--text);
  font-size: 11px;
}
.ref-chip-kind {
  font-family: var(--font-mono);
  font-size: 10px;
  color: var(--accent-text);
}
.ref-chip-label {
  max-width: 140px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.ref-chip-remove {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 16px;
  height: 16px;
  padding: 0;
  border: 0;
  border-radius: 999px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.ref-chip-remove:hover {
  background: var(--control-hover);
  color: var(--text-strong);
}
@media (prefers-reduced-motion: reduce) {
  .overlay-icon-btn {
    transition: none;
  }
}
</style>
