import { defineAsyncComponent } from "vue";
export * from "@desktop/sdk";
export * from "@desktop/contracts";
export * from "@desktop/ui/dateTime";
export * from "@desktop/ui/cron";
export * from "@desktop/ui/formatters";
export * from "@desktop/ui/clipboard";
export * from "@desktop/ui/locale";
export { createFallbackUuid } from "@desktop/core/id";
export * from "@desktop/ui/useNavigationHistory";
export * from "@desktop/ui/theme";
export * from "@desktop/ui/useMotion";
export * from "@desktop/ui/pageTransition";
export * from "@desktop/ui/useAppLoading";
export * from "@desktop/ui/useAppFeedback";
export * from "@desktop/ui/useMistyBerryDesktop";
export * from "@desktop/ui/useWindowSettings";
export * from "@desktop/ui/useToastFeedback";
export * from "@desktop/ui/useFormDraft";
export * from "@desktop/ui/layout/types";
export * from "@desktop/ui/layout/useAppLayout";

export type {
  CalendarOptions,
  DatePickerMode,
  DatePickerProps,
  DateRange,
  DateRangePickerProps,
} from "@desktop/ui/calendarPicker";

// Keep the Node entry usable by SDK tooling without an SFC loader.
export const WindowControls = defineAsyncComponent(() => import("@desktop/ui/WindowControls.vue"));
export const DatePicker = defineAsyncComponent(() => import("@desktop/ui/DatePicker.vue"));
export const DateRangePicker = defineAsyncComponent(
  () => import("@desktop/ui/DateRangePicker.vue"),
);
export const BucketPickerModal = defineAsyncComponent(
  () => import("@desktop/ui/BucketPickerModal.vue"),
);
export const TimeZoneSelect = defineAsyncComponent(() => import("@desktop/ui/TimeZoneSelect.vue"));
export const CronExpressionInput = defineAsyncComponent(
  () => import("@desktop/ui/CronExpressionInput.vue"),
);

// Standard application layouts
export const AppSidebarLayout = defineAsyncComponent(
  () => import("@desktop/ui/layout/AppSidebarLayout.vue"),
);
export const AppTopTabsLayout = defineAsyncComponent(
  () => import("@desktop/ui/layout/AppTopTabsLayout.vue"),
);
export const AppSplitPaneLayout = defineAsyncComponent(
  () => import("@desktop/ui/layout/AppSplitPaneLayout.vue"),
);
export const AppSinglePageLayout = defineAsyncComponent(
  () => import("@desktop/ui/layout/AppSinglePageLayout.vue"),
);
export const AppContextBar = defineAsyncComponent(
  () => import("@desktop/ui/layout/AppContextBar.vue"),
);

// Page transition & unified loading components
export const AppPageTransition = defineAsyncComponent(
  () => import("@desktop/ui/AppPageTransition.vue"),
);
export const AppLoadingOverlay = defineAsyncComponent(
  () => import("@desktop/ui/AppLoadingOverlay.vue"),
);
export const AppLoadingState = defineAsyncComponent(
  () => import("@desktop/ui/AppLoadingState.vue"),
);

// Fluent atomic UI components
export const SquareSwitch = defineAsyncComponent(() => import("@desktop/ui/SquareSwitch.vue"));
export const SearchBox = defineAsyncComponent(() => import("@desktop/ui/SearchBox.vue"));
export const EmptyState = defineAsyncComponent(() => import("@desktop/ui/EmptyState.vue"));
export const AppIcon = defineAsyncComponent(() => import("@desktop/ui/AppIcon.vue"));
export const FormModal = defineAsyncComponent(() => import("@desktop/ui/FormModal.vue"));
export const EnumTag = defineAsyncComponent(() => import("@desktop/ui/EnumTag.vue"));
export const CopyButton = defineAsyncComponent(() => import("@desktop/ui/CopyButton.vue"));
export const FeedbackToast = defineAsyncComponent(() => import("@desktop/ui/FeedbackToast.vue"));
export const MotionTransition = defineAsyncComponent(
  () => import("@desktop/ui/MotionTransition.vue"),
);
