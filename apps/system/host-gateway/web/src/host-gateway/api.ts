import type { DesktopHostGateway } from "@mistyberry/desktop-sdk";
import { engineLabel } from "./definitions/constants";
import { siteDraft, siteInput } from "./definitions/fields";
import type { Client, Confirmation, Engine, Site, SiteDraft } from "./definitions/types";
import { t } from "./i18n";

export interface ConfirmationPromptSpec {
  title: string;
  content: string;
  confirmLabel: string;
  cancelLabel: string;
  destructive: boolean;
}

export function buildConfirmationPrompt(action: Confirmation): ConfirmationPromptSpec {
  switch (action.kind) {
    case "deleteSite":
      return {
        title: t("confirmDeleteSiteTitle"),
        content: t("confirmDeleteContent", { name: action.target.name }),
        confirmLabel: t("delete"),
        cancelLabel: t("cancel"),
        destructive: true,
      };
    case "deleteCertificate":
      return {
        title: t("confirmDeleteCertTitle"),
        content: t("confirmDeleteContent", { name: action.target.name }),
        confirmLabel: t("delete"),
        cancelLabel: t("cancel"),
        destructive: true,
      };
    case "toggleAutoRenew": {
      const disabling = action.target.autoRenew;
      return {
        title: disabling ? t("confirmDisableAutoRenewTitle") : t("confirmEnableAutoRenewTitle"),
        content: disabling
          ? t("confirmDisableAutoRenewContent", { name: action.target.name })
          : t("confirmEnableAutoRenewContent", { name: action.target.name }),
        confirmLabel: disabling ? t("disableAutoRenew") : t("enableAutoRenew"),
        cancelLabel: t("cancel"),
        destructive: false,
      };
    }
    case "toggle": {
      const disabling = action.target.enabled;
      return {
        title: disabling ? t("confirmDisableSiteTitle") : t("confirmEnableSiteTitle"),
        content: disabling
          ? t("confirmDisableSiteContent", { name: action.target.name })
          : t("confirmEnableSiteContent", { name: action.target.name }),
        confirmLabel: disabling ? t("disable") : t("enable"),
        cancelLabel: t("cancel"),
        destructive: false,
      };
    }
  }
}

export function saveSite(api: DesktopHostGateway, draft: SiteDraft, site?: Site) {
  const input = siteInput(draft);
  return site
    ? api.updateSite(site.id, { ...input, version: site.version })
    : api.createSite(input);
}

export async function confirmChange(api: DesktopHostGateway, action: Confirmation) {
  const { id, version } = action.target;
  switch (action.kind) {
    case "deleteCertificate":
      await api.deleteCertificate(id, version);
      return t("certDeleted");
    case "toggleAutoRenew": {
      const next = !action.target.autoRenew;
      await api.updateCertificateRenewal(id, {
        autoRenew: next,
        renewBeforeDays: action.target.renewBeforeDays || 30,
        version,
      });
      return next ? t("autoRenewEnabledMsg") : t("autoRenewDisabledMsg");
    }
    case "deleteSite":
      await api.deleteSite(id, version);
      return t("siteDeletedMsg");
    case "toggle": {
      const draft = siteDraft(action.target);
      draft.enabled = !draft.enabled;
      await saveSite(api, draft, action.target);
      return draft.enabled ? t("siteEnabledMsg") : t("siteDisabledMsg");
    }
  }
}

export function gatewayError(error: unknown, importing = false) {
  if (error && typeof error === "object") {
    if ("code" in error && error.code === "gateway_certificate_in_use") {
      return t("errCertificateInUse");
    }
    if ("code" in error && error.code === "gateway_site_exists") {
      return t("errSiteExists");
    }
    if ("code" in error && error.code === "gateway_reserved_port") {
      return t("errReservedPort");
    }
    if ("code" in error && error.code === "gateway_port_protocol_conflict") {
      return t("errPortProtocolConflict");
    }
    if ("status" in error && error.status === 409) {
      return t("errConflict");
    }
  }
  if (importing) return t("errImportFailed");
  if (error instanceof Error && error.message.trim()) return error.message.trim();
  if (
    error &&
    typeof error === "object" &&
    "message" in error &&
    typeof error.message === "string" &&
    error.message.trim()
  ) {
    return error.message.trim();
  }
  return t("errGatewayRequestFailed");
}

export async function applyConfig(
  client: Pick<Client, "hostGateway" | "sudo">,
  engine: Engine,
  canManage: () => boolean,
) {
  if (engine === "builtin") {
    const result = await client.hostGateway.apply(engine);
    if (!result.applied || !result.reloaded) {
      throw new Error(result.message || t("errBuiltinApplyFailed"));
    }
    return result.message || t("builtinApplied");
  }
  let result;
  try {
    result = await client.hostGateway.apply(engine);
  } catch (error) {
    if (
      !error ||
      typeof error !== "object" ||
      !("code" in error) ||
      error.code !== "sudo_elevation_required"
    ) {
      throw error;
    }
    const status = await client.sudo.requestElevation(
      t("sudoReasonApply", { engine: engineLabel(engine) }),
    );
    if (!status.elevated || !canManage()) throw new Error(t("errSudoDenied"));
    result = await client.hostGateway.apply(engine);
  }
  if (!result.applied || !result.reloaded) {
    throw new Error(result.message || t("errApplyFailed"));
  }
  return result.message || t("configApplied");
}
