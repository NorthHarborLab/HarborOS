import { ApiError } from "../auth/api";
import type { nativeClient } from "../hostServices/native";
type Client = ReturnType<typeof nativeClient>;
export function localAccount(api: Client) {
  return api.get<{
    username: string;
    homeDirectory: string;
    hostAgentConnected: boolean;
    allowSudo: boolean;
    sudoActive: boolean;
  }>("/api/auth/me");
}

export async function secretOptions(api: Client) {
  const { items } = await api
    .get<{ items: { secretKey: string; name: string }[] }>("/api/system/secrets")
    .catch((error: unknown) => {
      // A gateway or terminal grant does not imply access to the vault.
      if (error instanceof ApiError && error.status === 403) {
        api.check();
        return { items: [] };
      }
      throw error;
    });
  return items.map(({ secretKey, name }) => ({
    reference: secretKey,
    path: secretKey,
    label: name || secretKey,
  }));
}

export async function terminalSecretOptions(api: Client) {
  const { items } = await api
    .get<{ items: { secretKey: string; name: string; scope?: "personal" | "service" }[] }>(
      "/api/system/secrets?scope=all",
    )
    .catch((error: unknown) => {
      // A terminal grant does not imply access to the vault.
      if (error instanceof ApiError && error.status === 403) {
        api.check();
        return { items: [] };
      }
      throw error;
    });
  return items.map(({ secretKey, name, scope }) => {
    if (scope === "personal") {
      return {
        reference: `personal:${secretKey}`,
        path: secretKey,
        label: `个人 · ${name || secretKey}`,
      };
    }
    return {
      reference: secretKey,
      path: secretKey,
      label: `服务 · ${name || secretKey}`,
    };
  });
}
