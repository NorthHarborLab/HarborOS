import { PERSON_RESOURCE } from "./constants";

export type PersonAction =
  | "read"
  | "create"
  | "edit"
  | "archive"
  | "reset-password"
  | "reset-mfa"
  | "unlock"
  | "create-highest";

export const personPermission = (action: PersonAction): string => `${PERSON_RESOURCE}/${action}`;
