import {
  createDesktopClient,
  type DesktopHostGateway,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";

type Client = ReturnType<typeof createDesktopClient>;

export function createGatewayClient(): Client {
  const base = createDesktopClient();

  async function request<T>(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    body?: unknown,
    version?: number,
  ): Promise<T> {
    const query = version === undefined ? undefined : { version };
    const { status, bodyText } = await base.appBackend.request({ method, path, body, query });
    const text = bodyText.trim();
    if (status < 200 || status >= 300) {
      let error: { code?: string; message?: string } | null = null;
      try {
        error = JSON.parse(text);
      } catch {
        // A transport failure can arrive without a JSON error body.
      }
      throw Object.assign(new Error(error?.message || `HTTP ${status} (${path})`), {
        status,
        code: error?.code || `http_${status}`,
      });
    }
    return JSON.parse(text) as T;
  }

  const site = (id: string) => "/sites/" + encodeURIComponent(id);
  const cert = (id: string) => "/certificates/" + encodeURIComponent(id);
  const hostGateway: DesktopHostGateway = {
    overview: () => request("GET", "/overview"),
    createSite: (input) => request("POST", "/sites", input),
    updateSite: (id, input) => request("PUT", site(id), input),
    deleteSite: (id, version) => request("DELETE", site(id), undefined, version),
    renderConfig: (engine) => request("POST", "/render-config", { engine }),
    apply: (engine) => request("POST", "/apply", { engine }),
    generateSelfSigned: (input) => request("POST", "/certificates/self-signed", input),
    importCertificate: (input) => request("POST", "/certificates/import", input),
    issueAcme: (input) => request("POST", "/certificates/acme", input),
    renewCertificate: (id, version) => request("POST", cert(id) + "/renew", { version }),
    updateCertificateRenewal: (id, input) => request("PUT", cert(id) + "/renewal", input),
    deleteCertificate: (id, version) => request("DELETE", cert(id), undefined, version),
    renewalSchedule: () => request("GET", "/renewal-schedule"),
    updateRenewalSchedule: (input) => request("PUT", "/renewal-schedule", input),
  };

  return {
    ...base,
    hostGateway,
    permissions: { ...base.permissions, can: () => Promise.resolve(true) },
    onWindowOpened(listener) {
      const stopWindow = base.onWindowOpened(listener);
      const stopIntent = base.intents.onReceive(({ intent, payload }) => {
        if (intent === "open-proxy-port" && payload && typeof payload === "object") {
          listener({ ...payload, intent } as DesktopOpenParams);
        }
      });
      return () => {
        stopWindow();
        stopIntent();
      };
    },
  };
}
