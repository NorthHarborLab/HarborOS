export const PERSON_RESOURCE = "identity.person";
export const PAGE_SIZE = 20;
export const LOOKUP_PAGE_SIZE = 100;

export const LOGIN_SHELL_OPTIONS = [
  "/bin/bash",
  "/bin/sh",
  "/usr/bin/zsh",
  "/usr/sbin/nologin",
] as const;

export const DEFAULT_LOGIN_SHELL = "/bin/bash";
export const POSIX_USERNAME_PATTERN = /^[a-z_][a-z0-9_-]{0,31}$/;

export const PERSON_FIELDS = [
  "username",
  "displayName",
  "email",
  "phoneNumber",
  "birthday",
  "lastLoginAt",
  "lastLoginIp",
  "roleIds",
  "isActive",
  "isArchived",
  "allowMultipleSessions",
  "maxSessions",
  "linuxUid",
  "linuxGid",
  "homeDirectory",
  "loginShell",
  "linuxGroups",
  "isSuperAdmin",
  "allowSudo",
  "isRoot",
] as const;

export type PersonField = (typeof PERSON_FIELDS)[number];
