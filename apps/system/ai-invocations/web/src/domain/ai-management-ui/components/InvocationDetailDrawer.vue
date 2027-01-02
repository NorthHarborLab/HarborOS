<script setup lang="ts">
import { EmptyState, type DesktopAiInvocation } from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { connectAi } from "../api";
import {
  costReasonLabel,
  invocationCostHeadline,
  invocationPricingDetails,
  invocationTokenCostRows,
  invocationUsageDetails,
} from "../definitions/costPresentation";
import { formatChinaTime } from "../definitions/time";
import {
  formatGroupedDecimal,
  invocationDurationText,
  invocationTokenSlices,
  type DistributionSlice,
} from "../definitions/usageAnalytics";
import { t } from "../i18n";
import EChartCanvas, { type AnalyticsChartOption, type ChartThemeTokens } from "./EChartCanvas.vue";
import TokenCostGrid from "./TokenCostGrid.vue";

const props = defineProps<{
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  readableFields: ReadonlySet<string>;
  row?: DesktopAiInvocation;
}>();
const emit = defineEmits<{
  close: [];
}>();

const closeButton = ref<HTMLButtonElement>();
const drawer = ref<HTMLElement>();
const isOverlay = ref(false);
let previousFocus: HTMLElement | null = null;
let overlayMedia: MediaQueryList | undefined;

const mainDetails = computed(() => {
  if (!props.row) return [];
  const definitions: Array<[string, string, (value: unknown) => string]> = [
    [t("drawer.caller"), "callerId", textValue],
    [t("drawer.createdAt"), "createdAt", formatChinaTime],
    [t("drawer.completedAt"), "completedAt", formatChinaTime],
  ];
  const items = definitions.flatMap(([label, field, format]) => {
    if (!props.readableFields.has(field)) return [];
    return [{ label, value: format(props.row?.[field]) }];
  });
  const duration = invocationDurationText(props.row, props.readableFields);
  if (duration) items.push({ label: t("drawer.duration"), value: duration });
  if (
    props.row.costStatus === "unknown" &&
    props.readableFields.has("costReason") &&
    props.row.costReason
  ) {
    items.push({ label: t("drawer.costReason"), value: costReasonLabel(props.row.costReason) });
  }
  return items;
});

const technicalDetails = computed(() => {
  if (!props.row) return [];
  const definitions: Array<[string, string]> = [
    [t("drawer.invocationId"), "id"],
    [t("drawer.policyVersion"), "policyVersion"],
    [t("drawer.attemptCount"), "attemptCount"],
    [t("drawer.errorCode"), "errorCode"],
  ];
  return definitions.flatMap(([label, field]) => {
    if (field !== "id" && !props.readableFields.has(field)) return [];
    return [{ label, value: textValue(props.row?.[field]) }];
  });
});

const tokenCostRows = computed(() =>
  props.row && props.row.source === "ai"
    ? invocationTokenCostRows(props.row, props.readableFields)
    : [],
);
const tokenSlices = computed(() => invocationTokenSlices(props.row, props.readableFields));
const usageDetails = computed(() =>
  props.row ? invocationUsageDetails(props.row, props.readableFields) : [],
);
const pricingDetails = computed(() =>
  props.row ? invocationPricingDetails(props.row, props.readableFields) : [],
);

function buildTokenChartOption(tokens: ChartThemeTokens): AnalyticsChartOption | undefined {
  if (tokenSlices.value.length === 0) return undefined;
  const colorOf = (key: DistributionSlice["colorKey"]) =>
    key === "success" ? tokens.success : key === "purple" ? tokens.purple : tokens.accent;
  return {
    series: [
      {
        center: ["50%", "50%"],
        data: tokenSlices.value.map((slice) => ({
          itemStyle: { color: colorOf(slice.colorKey) },
          name: slice.label,
          value: slice.value,
        })),
        itemStyle: { borderColor: tokens.surface, borderRadius: 3, borderWidth: 2 },
        label: { show: false },
        labelLine: { show: false },
        radius: ["54%", "84%"],
        type: "pie",
      },
    ],
    tooltip: {
      triggerOn: "click",
      backgroundColor: tokens.surfaceElevated,
      borderColor: tokens.border,
      textStyle: { color: tokens.text, fontSize: 12 },
      trigger: "item",
      formatter(params) {
        const item = Array.isArray(params) ? params[0] : params;
        const slice = tokenSlices.value[item?.dataIndex ?? 0];
        if (!slice) return "";
        return `${slice.label}: ${formatGroupedDecimal(slice.raw)} Tokens (${slice.percentText})`;
      },
    },
  };
}

const drawerCost = computed(() => {
  if (!props.row) return { amount: "—", currency: "" };
  const amount = props.readableFields.has("costAmount")
    ? textValue(props.row.costAmount)
    : invocationCostHeadline(props.row, props.readableFields);
  const currency =
    props.readableFields.has("costCurrency") && typeof props.row.costCurrency === "string"
      ? props.row.costCurrency
      : "";
  return { amount, currency };
});

onMounted(() => {
  overlayMedia = window.matchMedia("(max-width: 1099px)");
  updateOverlayMode(overlayMedia);
  overlayMedia.addEventListener("change", updateOverlayMode);
});

watch(
  () => props.row,
  async (row, previous) => {
    if (row && !previous) {
      previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      window.addEventListener("keydown", onKeydown);
      if (isOverlay.value) {
        await nextTick();
        closeButton.value?.focus();
      }
    } else if (!row && previous) {
      window.removeEventListener("keydown", onKeydown);
      if (isOverlay.value) previousFocus?.focus();
      previousFocus = null;
    }
  },
);

onBeforeUnmount(() => {
  window.removeEventListener("keydown", onKeydown);
  overlayMedia?.removeEventListener("change", updateOverlayMode);
});

function onKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape" && props.row) {
    emit("close");
    return;
  }
  if (event.key !== "Tab" || !isOverlay.value || !drawer.value) return;
  const focusable = Array.from(
    drawer.value.querySelectorAll<HTMLElement>(
      'button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
    ),
  );
  if (focusable.length === 0) return;
  const first = focusable[0];
  const last = focusable.at(-1);
  if (event.shiftKey && document.activeElement === first) {
    event.preventDefault();
    last?.focus();
  } else if (!event.shiftKey && document.activeElement === last) {
    event.preventDefault();
    first?.focus();
  }
}

function updateOverlayMode(event: MediaQueryList | MediaQueryListEvent): void {
  isOverlay.value = event.matches;
}

function readableText(value: unknown, field: string): string {
  return props.readableFields.has(field) ? textValue(value) : t("common.noViewPermission");
}

function textValue(value: unknown): string {
  return typeof value === "string" && value ? value : "—";
}
</script>

<template>
  <Teleport to="body">
    <div
      v-if="row"
      class="drawer-backdrop"
      :class="{ overlay: isOverlay }"
      role="presentation"
      @mousedown.self="isOverlay && emit('close')"
    >
      <aside
        ref="drawer"
        class="invocation-drawer"
        :role="isOverlay ? 'dialog' : 'complementary'"
        :aria-modal="isOverlay ? 'true' : undefined"
        aria-labelledby="invocation-detail-title"
        data-testid="invocation-detail-drawer"
      >
        <header class="drawer-header">
          <div>
            <h2 id="invocation-detail-title">{{ t("drawer.title") }}</h2>
            <span>{{ formatChinaTime(row.createdAt) }}</span>
          </div>
          <button
            ref="closeButton"
            class="drawer-close"
            type="button"
            :aria-label="t('drawer.closeAria')"
            @click="emit('close')"
          >
            {{ t("common.close") }}
          </button>
        </header>
        <div class="drawer-body">
          <section class="drawer-summary">
            <div class="drawer-identity">
              <EnumTag
                v-if="readableFields.has('status')"
                :dictionaries="dictionaries"
                dictionary="enum.ai-execution-status"
                :value="row.status"
              />
              <div class="drawer-model">
                <strong>{{ readableText(row.model, "model") }}</strong>
                <span>{{ readableText(row.provider, "provider") }}</span>
              </div>
            </div>
            <div class="drawer-total">
              <span>{{ t("columns.invocationCost") }}</span>
              <div>
                <strong>{{ drawerCost.amount }}</strong>
                <b v-if="drawerCost.currency">{{ drawerCost.currency }}</b>
              </div>
              <small>{{ t("drawer.costNote") }}</small>
            </div>
          </section>

          <section class="drawer-section">
            <h3>{{ t("drawer.sectionInfo") }}</h3>
            <dl class="detail-list">
              <div v-if="readableFields.has('scene')">
                <dt>{{ t("columns.business") }}</dt>
                <dd>{{ textValue(row.scene) }}</dd>
              </div>
              <div v-if="readableFields.has('source')">
                <dt>{{ t("drawer.source") }}</dt>
                <dd>
                  <span v-if="row.source === 'speech'">{{ t("common.speech") }}</span>
                  <EnumTag
                    v-else
                    :dictionaries="dictionaries"
                    dictionary="enum.ai-source"
                    :value="row.source"
                  />
                </dd>
              </div>
              <div v-for="item in mainDetails" :key="item.label">
                <dt>{{ item.label }}</dt>
                <dd>{{ item.value }}</dd>
              </div>
            </dl>
          </section>

          <section v-if="row.source === 'ai'" class="drawer-section">
            <header class="drawer-section-heading">
              <h3>{{ t("drawer.sectionTokenCost") }}</h3>
              <span v-if="readableFields.has('pricingCurrency') && row.pricingCurrency">
                {{ t("drawer.currencyUnit", { currency: row.pricingCurrency }) }}
              </span>
            </header>
            <div v-if="tokenSlices.length > 1" class="drawer-token-visual">
              <div class="drawer-mini-donut">
                <EChartCanvas
                  :aria-label="t('drawer.donutAria')"
                  :build-option="buildTokenChartOption"
                  :height="96"
                  :render-key="tokenSlices"
                />
              </div>
              <ul class="drawer-token-legend">
                <li v-for="slice in tokenSlices" :key="slice.key">
                  <span>{{ slice.label }}</span>
                  <strong>{{ formatGroupedDecimal(slice.raw) }} ({{ slice.percentText }})</strong>
                </li>
              </ul>
            </div>
            <TokenCostGrid v-if="tokenCostRows.length" :rows="tokenCostRows" />
            <EmptyState
              v-else
              compact
              icon="lucide:shield-off"
              :title="t('drawer.noTokenCostPerm')"
            />
            <div v-if="pricingDetails.length" class="pricing-snapshot">
              <span v-for="item in pricingDetails" :key="item">{{ item }}</span>
            </div>
          </section>

          <section v-if="row.source !== 'ai'" class="drawer-section">
            <h3>{{ t("drawer.sectionUsageCost") }}</h3>
            <dl v-if="usageDetails.length" class="detail-list">
              <div v-for="item in usageDetails" :key="item.label">
                <dt>{{ item.label }}</dt>
                <dd>{{ item.value }}</dd>
              </div>
            </dl>
            <EmptyState
              v-else
              compact
              icon="lucide:inbox"
              :title="
                row.source === 'image' ? t('records.imageCountNote') : t('drawer.noUpstreamUsage')
              "
            />
          </section>

          <details v-if="technicalDetails.length" class="drawer-section technical-details">
            <summary>{{ t("drawer.sectionTechnical") }}</summary>
            <dl class="detail-list">
              <div v-for="item in technicalDetails" :key="item.label">
                <dt>{{ item.label }}</dt>
                <dd class="technical-value">{{ item.value }}</dd>
              </div>
            </dl>
          </details>
        </div>
      </aside>
    </div>
  </Teleport>
</template>
