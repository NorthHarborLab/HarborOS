import type { DesktopAuditFilters } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";

export const PAGE_SIZE = 20;
export const MAX_EXPORT_HISTORY = 100;

export const categoryLabels: Record<NonNullable<DesktopAuditFilters["category"]>, string> = {
  get authorization() {
    return t("category.authorization");
  },
  get login() {
    return t("category.login");
  },
  get operation() {
    return t("category.operation");
  },
  get sensitive() {
    return t("category.sensitive");
  },
};

export const outcomeLabels: Record<NonNullable<DesktopAuditFilters["outcome"]>, string> = {
  get Denied() {
    return t("outcome.Denied");
  },
  get Failed() {
    return t("outcome.Failed");
  },
  get Succeeded() {
    return t("outcome.Succeeded");
  },
};

export const auditFieldLabels = {
  get actorId() {
    return t("field.actorId");
  },
  get actorName() {
    return t("field.actorName");
  },
  get authorizationDecisionId() {
    return t("field.authorizationDecisionId");
  },
  get category() {
    return t("field.category");
  },
  get changedFields() {
    return t("field.changedFields");
  },
  get correlationId() {
    return t("field.correlationId");
  },
  get errorCode() {
    return t("field.errorCode");
  },
  get eventId() {
    return t("field.eventId");
  },
  get initiator() {
    return t("field.initiator");
  },
  get occurredAtUtc() {
    return t("field.occurredAtUtc");
  },
  get operation() {
    return t("field.operation");
  },
  get outcome() {
    return t("field.outcome");
  },
  get reason() {
    return t("field.reason");
  },
  get receivedAtUtc() {
    return t("field.receivedAtUtc");
  },
  get sourceService() {
    return t("field.sourceService");
  },
  get targetId() {
    return t("field.targetId");
  },
  get targetResource() {
    return t("field.targetResource");
  },
};
