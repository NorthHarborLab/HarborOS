import { createDesktopClient } from "@mistyberry/desktop-sdk";
export const client = createDesktopClient();
export const errorMessage = (error: unknown): string =>
  error instanceof Error ? error.message : "请求失败，请重试";
