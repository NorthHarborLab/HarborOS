import { defineStore } from "pinia";
import QRCode from "qrcode";
import { computed, ref } from "vue";

import { ApiError, authApi, desktopSession } from "./api";
import type {
  AuthCapabilities,
  AuthPhase,
  AuthResult,
  CibaChallenge,
  CibaPollResult,
  CurrentUser,
  MfaSetup,
} from "./types";

const defaultCapabilities: AuthCapabilities = {
  webPasswordlessEnabled: false,
  cibaLoginEnabled: false,
  passkeyLoginEnabled: false,
  passwordLoginEnabled: true,
  requirePasswordlessForAdmins: false,
  cibaChallengeTtlSeconds: 120,
  stepUpApprovalEnabled: false,
  sshCaEnabled: false,
  keyStoreProvider: "Software",
  keyStoreHardwareBacked: false,
};

function messageOf(error: unknown): string {
  if (error instanceof ApiError || error instanceof Error) return error.message;
  return "操作未完成，请稍后重试";
}

export const useAuthStore = defineStore("desktop-auth", () => {
  const user = ref<CurrentUser>();
  const permissions = ref<string[]>([]);
  const isHighestAdministrator = ref(false);
  const phase = ref<AuthPhase>("initializing");
  const busy = ref(false);
  const error = ref("");
  const mfaSetup = ref<MfaSetup>();
  const capabilities = ref<AuthCapabilities>({ ...defaultCapabilities });
  const cibaChallenge = ref<CibaChallenge>();
  let pendingLogin: { identifier: string; password: string } | undefined;
  let operation = 0;

  const authenticated = computed(() => phase.value === "authenticated" && user.value !== undefined);

  function clear(): void {
    operation += 1;
    desktopSession.invalidate(false);
    pendingLogin = undefined;
    user.value = undefined;
    permissions.value = [];
    isHighestAdministrator.value = false;
    mfaSetup.value = undefined;
    cibaChallenge.value = undefined;
    phase.value = "login";
    busy.value = false;
    error.value = "";
  }

  async function apply(result: AuthResult): Promise<void> {
    desktopSession.set(result.accessToken);
    phase.value = result.step;
    mfaSetup.value = undefined;
    cibaChallenge.value = undefined;
    pendingLogin = undefined;
    if (result.step === "authenticated") await refreshAccess();
    else {
      user.value = undefined;
      permissions.value = [];
      isHighestAdministrator.value = false;
    }
  }

  async function run(action: () => Promise<void>): Promise<void> {
    const current = ++operation;
    busy.value = true;
    error.value = "";
    try {
      await action();
    } catch (caught: unknown) {
      if (
        current === operation &&
        !(caught instanceof DOMException && caught.name === "AbortError")
      )
        error.value = messageOf(caught);
      throw caught;
    } finally {
      if (current === operation) busy.value = false;
    }
  }

  async function refreshCapabilities(): Promise<void> {
    capabilities.value = await authApi.capabilities();
  }

  async function refreshAccess(): Promise<void> {
    const currentUser = await authApi.me();
    const access = await authApi.access();
    desktopSession.set("cookie-session");
    user.value = currentUser;
    isHighestAdministrator.value = access.isHighestAdministrator;
    permissions.value = access.permissions.flatMap((entry) =>
      entry.actions.map((action) => `${entry.resource}/${action}`),
    );
    phase.value = "authenticated";
  }

  async function initialize(): Promise<void> {
    await refreshCapabilities();
    phase.value = "initializing";
    try {
      const status = await authApi.bootstrapStatus();
      if (!status.initialized) {
        phase.value = "bootstrap";
        return;
      }
      await run(refreshAccess);
    } catch (caught: unknown) {
      if (caught instanceof ApiError && caught.status === 401) clear();
      else clear();
    }
  }

  const bootstrap = (input: {
    username: string;
    displayName: string;
    password: string;
  }): Promise<void> => run(async () => apply(await authApi.bootstrap(input)));

  const login = (identifier: string, password: string): Promise<void> =>
    run(async () => {
      try {
        await apply(await authApi.login(identifier, password));
      } catch (caught: unknown) {
        if (caught instanceof ApiError && caught.code === "mfa_totp_required") {
          pendingLogin = { identifier, password };
          phase.value = "verify-mfa";
          error.value = "";
          return;
        }
        throw caught;
      }
    });

  const startCiba = (identifier: string): Promise<void> =>
    run(async () => {
      cibaChallenge.value = await authApi.startCibaLogin(identifier);
    });
  async function pollCibaOnce(): Promise<CibaPollResult | undefined> {
    return undefined;
  }
  function cancelCiba(): void {
    cibaChallenge.value = undefined;
    error.value = "";
  }
  const loginWithPasskey = (identifier?: string): Promise<void> =>
    run(async () => {
      await authApi.beginPasskeyLogin(identifier);
    });
  const changeInitialPassword = (currentPassword: string, newPassword: string): Promise<void> =>
    run(async () => apply(await authApi.changePassword(currentPassword, newPassword)));
  const startMfa = (): Promise<void> =>
    run(async () => {
      const setup = await authApi.startMfa();
      mfaSetup.value = {
        ...setup,
        qrImage: await QRCode.toDataURL(setup.otpAuthUri, { margin: 1, width: 220 }),
      };
    });
  const confirmMfa = (code: string): Promise<void> =>
    run(async () => apply(await authApi.confirmMfa(code)));
  const verifyMfa = (code: string, _trustDevice: boolean): Promise<void> =>
    run(async () => {
      void _trustDevice;
      if (!pendingLogin) {
        phase.value = "login";
        throw new ApiError(401, "auth_session_required", "请先输入用户名和密码");
      }
      await apply(await authApi.login(pendingLogin.identifier, pendingLogin.password, code));
    });

  async function logout(): Promise<void> {
    try {
      await run(() => authApi.logout());
    } finally {
      clear();
    }
  }

  function can(permission: string): boolean {
    return permissions.value.includes(permission);
  }

  window.addEventListener("desktop:session-expired", clear);

  return {
    user,
    permissions,
    isHighestAdministrator,
    phase,
    busy,
    error,
    mfaSetup,
    capabilities,
    cibaChallenge,
    authenticated,
    initialize,
    bootstrap,
    refreshAccess,
    refreshCapabilities,
    login,
    startCiba,
    pollCibaOnce,
    cancelCiba,
    loginWithPasskey,
    changeInitialPassword,
    startMfa,
    confirmMfa,
    verifyMfa,
    logout,
    clear,
    can,
  };
});
