import type { DesktopOpenParams } from "./index";

export interface WidgetSize {
  columns: number;
  rows: number;
}
export interface DesktopWidgetDefinition {
  id: string;
  name: string;
  icon: string;
  minSize: WidgetSize;
  defaultSize: WidgetSize;
  maxSize: WidgetSize;
  contentOnly?: boolean;
  /** Defaults to true. Disable to position this widget freely in desktop pixels. */
  snapToGrid?: boolean;
  popover?: { width: number; height: number };
}
export interface WidgetBounds extends WidgetSize {
  width: number;
  height: number;
}
export interface DesktopWidgetContext extends WidgetBounds {
  id: string;
  mode: "widget" | "widget-popover";
}
export interface DesktopWidgets {
  list(): Promise<(DesktopWidgetDefinition & { added: boolean })[]>;
  add(id: string): Promise<boolean>;
  remove(id: string): Promise<boolean>;
  openPopover(): Promise<void>;
  closePopover(): Promise<void>;
  openApp(params?: DesktopOpenParams): Promise<void>;
}

export interface DesktopWidgetClient extends DesktopWidgets {
  onResize(listener: (bounds: WidgetBounds) => void): () => void;
  onVisibilityChange(listener: (visible: boolean) => void): () => void;
}
