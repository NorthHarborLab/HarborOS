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

export type {
  CalendarOptions,
  DatePickerMode,
  DatePickerProps,
  DateRange,
  DateRangePickerProps,
} from "@desktop/ui/calendarPicker";

// Keep the Node entry usable by SDK tooling without an SFC loader.
export const DatePicker = defineAsyncComponent(() => import("@desktop/ui/DatePicker.vue"));
export const DateRangePicker = defineAsyncComponent(
  () => import("@desktop/ui/DateRangePicker.vue"),
);
export const BucketPickerModal = defineAsyncComponent(
  () => import("@desktop/ui/BucketPickerModal.vue"),
);
