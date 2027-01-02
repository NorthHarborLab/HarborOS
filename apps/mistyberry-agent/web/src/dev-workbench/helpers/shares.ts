import type {
  DesktopDevShare,
  DesktopDevShareRequest,
  DesktopDevQuoteReference,
} from "@mistyberry/desktop-sdk";
import { createRequestId } from "./turnSubmission";

export function validShareAccount(value: string) {
  return /^[1-9][0-9]{0,18}$/u.test(value) && BigInt(value) <= 9223372036854775807n;
}

export function createShareSubmission(reference: DesktopDevQuoteReference) {
  let pending: DesktopDevShareRequest | undefined;
  return (recipientAccountId: string, minutes: DesktopDevShareRequest["minutes"]) => {
    if (!validShareAccount(recipientAccountId)) throw new Error("请填写有效的后台账号编号");
    if (pending?.recipientAccountId !== recipientAccountId || pending.minutes !== minutes) {
      pending = { recipientAccountId, minutes, reference, requestId: createRequestId() };
    }
    return pending;
  };
}

export function checkShareView(item: DesktopDevShare, response: DesktopDevShare, now = Date.now()) {
  if (
    item.shareId !== response.shareId ||
    item.recipientAccountId !== response.recipientAccountId ||
    item.ownerAccountId !== response.ownerAccountId ||
    item.expiresAt !== response.expiresAt
  )
    throw new Error("分享信息已变化，请刷新后重试");
  const remaining = Date.parse(item.expiresAt) - now;
  if (!Number.isFinite(remaining) || remaining <= 0) throw new Error("分享已过期，请刷新列表");
  return Math.min(remaining, 60000);
}
