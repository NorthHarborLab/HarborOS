import type { InjectionKey } from "vue";

export const LOGIN_PAGE_VARIANTS = ["deep-mistyberry", "graphite-gateway", "quiet-console"] as const;

export type LoginPageVariant = (typeof LOGIN_PAGE_VARIANTS)[number];

export const DEFAULT_LOGIN_PAGE: LoginPageVariant = "deep-mistyberry";
export const loginPageVariantKey: InjectionKey<LoginPageVariant> = Symbol("login-page-variant");

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

export function parseLoginPageVariant(value: unknown): LoginPageVariant {
  if (!isRecord(value) || value.loginPage === undefined) return DEFAULT_LOGIN_PAGE;
  return LOGIN_PAGE_VARIANTS.includes(value.loginPage as LoginPageVariant)
    ? (value.loginPage as LoginPageVariant)
    : DEFAULT_LOGIN_PAGE;
}

export async function loadLoginPageVariant(): Promise<LoginPageVariant> {
  try {
    const response = await fetch("/desktop-config.json", { cache: "no-store" });
    if (!response.ok) return DEFAULT_LOGIN_PAGE;
    return parseLoginPageVariant((await response.json()) as unknown);
  } catch {
    return DEFAULT_LOGIN_PAGE;
  }
}
