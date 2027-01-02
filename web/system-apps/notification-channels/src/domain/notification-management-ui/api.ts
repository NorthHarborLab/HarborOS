import type { DesktopNotificationsAdmin } from "@mistyberry/desktop-sdk";
import type { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
export interface PaneProps {
  admin: DesktopNotificationsAdmin;
  toast: ReturnType<typeof useToastFeedback>;
  canEdit: boolean;
  canTest: boolean;
}
export function errorMessage(error: unknown): string {
  if (error instanceof Error && "status" in error && error.status === 409)
    return error.message + "。请关闭弹窗，刷新后重试";
  return error instanceof Error ? error.message : "操作失败，请重试";
}

export async function gridPage<T>(load: () => Promise<T[]>, fail: (message: string) => void) {
  try {
    const result = await load();
    return { result, page: { total: result.length } };
  } catch (error) {
    fail(errorMessage(error));
    return { result: [], page: { total: 0 } };
  }
}
