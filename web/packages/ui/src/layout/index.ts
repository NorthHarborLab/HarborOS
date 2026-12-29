import { defineAsyncComponent } from "vue";

export * from "./types";
export * from "./useAppLayout";

export const AppContextBar = defineAsyncComponent(() => import("./AppContextBar.vue"));
export const AppSidebarLayout = defineAsyncComponent(() => import("./AppSidebarLayout.vue"));
export const AppTopTabsLayout = defineAsyncComponent(() => import("./AppTopTabsLayout.vue"));
export const AppSplitPaneLayout = defineAsyncComponent(() => import("./AppSplitPaneLayout.vue"));
export const AppSinglePageLayout = defineAsyncComponent(() => import("./AppSinglePageLayout.vue"));
