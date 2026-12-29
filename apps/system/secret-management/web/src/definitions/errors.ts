import { t } from "../i18n";

export interface SecretErrorView {
  clearSensitive: boolean;
  message: string;
}

export function secretErrorView(caught: unknown): SecretErrorView {
  const item = caught as { status?: number; code?: string; message?: string };
  if (item.code === "usb_key_required")
    return {
      clearSensitive: false,
      message: t("err.usbRequired"),
    };
  if (item.code === "usb_key_mismatch")
    return {
      clearSensitive: true,
      message: t("err.usbMismatch"),
    };
  if (item.code === "usb_key_not_bound")
    return {
      clearSensitive: false,
      message: t("err.usbNotBound"),
    };
  if (item.code === "vault_tpm_unavailable")
    return {
      clearSensitive: true,
      message: t("err.tpmUnavailable"),
    };
  if (item.code === "vault_owner_required")
    return { clearSensitive: true, message: t("err.ownerRequired") };
  if (item.code === "folder_not_empty")
    return { clearSensitive: false, message: t("err.folderNotEmpty") };
  if (item.code === "vault_protection_changed")
    return { clearSensitive: true, message: t("err.protectionChanged") };
  if (item.code === "vault_locked" || item.code === "vault_password_invalid")
    return { clearSensitive: false, message: item.message || t("err.passwordInvalid") };
  if (item.code === "folder_exists")
    return { clearSensitive: false, message: t("err.folderExists") };
  if (item.code === "ssh_ca_disabled" || item.code === "ssh_ca_not_activated")
    return { clearSensitive: true, message: t("err.sshCaDisabled") };
  if (item.code === "step_up_approval_disabled")
    return { clearSensitive: true, message: t("err.stepUpDisabled") };
  if (item.status === 503 && item.code === "audit_persistence_failed")
    return {
      clearSensitive: false,
      message: t("err.auditPersistenceFailed"),
    };
  if (item.status === 409 && item.code === "mfa_unavailable")
    return {
      clearSensitive: true,
      message: t("err.mfaUnavailable"),
    };
  if (item.status === 409) return { clearSensitive: false, message: t("err.versionConflict") };
  if (item.status === 428) return { clearSensitive: false, message: t("err.mfaRequired") };
  if (item.status === 401 && item.code === "invalid-credentials")
    return { clearSensitive: false, message: t("err.invalidMfaCode") };
  if (item.status === 401) return { clearSensitive: true, message: t("err.sessionExpired") };
  if (item.status === 403) return { clearSensitive: true, message: t("err.forbidden") };
  return { clearSensitive: false, message: item.message || t("err.operationFailed") };
}
