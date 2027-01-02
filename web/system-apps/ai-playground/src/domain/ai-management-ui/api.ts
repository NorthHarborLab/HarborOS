import { createDesktopClient } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
export function connectAi() {
  const client = createDesktopClient();
  const theme = bindModuleTheme(client);
  return {
    ...client,
    async initialize() {
      const context = await client.ready();
      theme.initialize(context);
      return context;
    },
    destroy() {
      theme.stop();
      client.destroy();
    },
  };
}
export function errorMessage(error: unknown): string {
  const message = error instanceof Error ? error.message : "操作未完成，请稍后重试";
  return Reflect.get(Object(error), "status") === 409 ? `${message}（当前草稿已保留）` : message;
}
export function safeTotal(value: unknown): number {
  const total = typeof value === "number" ? value : Number(value);
  if (!Number.isSafeInteger(total) || total < 0) throw new Error("记录总数超出浏览器安全分页范围");
  return total;
}
