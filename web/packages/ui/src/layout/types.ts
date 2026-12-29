import type { PageTransitionDirection } from "../pageTransition";

export type AppLayoutMode = "sidebar" | "top-tabs" | "split-pane" | "single-page" | "custom";

export interface AppNavItem {
  id: string;
  label: string;
  icon?: string;
  badge?: string | number;
  group?: string;
  disabled?: boolean;
  hidden?: boolean;
  title?: string;
}

export interface AppNavGroup {
  key: string;
  label?: string;
  items: AppNavItem[];
}

export interface LayoutStorageAdapter {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export interface AppSidebarLayoutProps {
  items: readonly AppNavItem[];
  modelValue?: string;
  collapsed?: boolean;
  defaultCollapsed?: boolean;
  collapsible?: boolean;
  persistenceKey?: string;
  autoCollapseWidth?: number;
  sidebarWidth?: number;
  collapsedWidth?: number;
  collapseButtonPosition?: "top" | "bottom";
  animated?: boolean;
  transitionDirection?: PageTransitionDirection;
  loading?: boolean;
  loadingText?: string;
  contentPadding?: boolean;
  ariaLabel?: string;
}

export interface AppTopTabsLayoutProps {
  items: readonly AppNavItem[];
  modelValue?: string;
  animated?: boolean;
  transitionDirection?: PageTransitionDirection;
  loading?: boolean;
  loadingText?: string;
  contentPadding?: boolean;
  ariaLabel?: string;
}

export interface AppSplitPaneLayoutProps {
  listWidth?: number | string;
  minListWidth?: number;
  maxListWidth?: number;
  collapseBreakpoint?: number;
  activePane?: "list" | "detail";
  hasSelection?: boolean;
  resizable?: boolean;
  loading?: boolean;
  loadingText?: string;
  detailLoading?: boolean;
  backLabel?: string;
}

export interface AppSinglePageLayoutProps {
  loading?: boolean;
  loadingText?: string;
  padded?: boolean;
  scrollable?: boolean;
  maxWidth?: number | string;
}

export interface AppContextBarProps {
  bordered?: boolean;
  dense?: boolean;
  ariaLabel?: string;
}
