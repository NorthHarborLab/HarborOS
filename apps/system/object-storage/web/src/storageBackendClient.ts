import { createDesktopClient } from "@mistyberry/desktop-sdk";

type Client = ReturnType<typeof createDesktopClient>;
type Query = Record<string, string | number | undefined>;

export function createStorageHostClient(): Client {
  const base = createDesktopClient();

  async function request<T>(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    body?: unknown,
    query?: Query,
  ): Promise<T> {
    const { status, bodyText } = await base.appBackend.request({ method, path, body, query });
    const text = bodyText.trim();
    if (status < 200 || status >= 300) {
      let error;
      try {
        error = JSON.parse(text);
      } catch {
        // The gateway may return an empty or plain-text error.
      }
      throw Object.assign(
        new Error(typeof error?.message === "string" ? error.message : `HTTP ${status} on ${path}`),
        { status, code: error?.code ?? `http_${status}` },
      );
    }
    return (text ? JSON.parse(text) : undefined) as T;
  }

  const provider = (id: string) => `/providers/${encodeURIComponent(id)}`;
  const bucket = (id: string) => `/buckets/${encodeURIComponent(id)}`;
  return {
    ...base,
    permissions: { ...base.permissions, can: () => Promise.resolve(true) },
    storageAdmin: {
      ...base.storageAdmin,
      providers: (query) => request("GET", "/providers", undefined, { ...query }),
      providerSecretRecords: () => request("GET", "/secrets"),
      createProvider: (input) => request("POST", "/providers", input),
      updateProvider: (id, input) => request("PUT", provider(id), input),
      deleteProvider: (id, version) => request("DELETE", provider(id), undefined, { version }),
      testProvider: (id) => request("POST", provider(id) + "/test"),
      profiles: () => request("GET", "/profiles"),
      buckets: (query) => request("GET", "/buckets", undefined, { ...query }),
      createBucket: (input) => request("POST", "/buckets", input),
      updateBucket: (id, input) => request("PUT", bucket(id), input),
      deleteBucket: (id, version) => request("DELETE", bucket(id), undefined, { version }),
      bucketAccountOptions: () => request("GET", "/accounts"),
      bucketPermissions: (id) => request("GET", bucket(id) + "/permissions"),
      updateBucketPermissions: (id, input) => request("PUT", bucket(id) + "/permissions", input),
      maintenancePolicy: () => request("GET", "/maintenance-policy"),
      updateMaintenancePolicy: (input) => request("PUT", "/maintenance-policy", input),
      cacheStatus: () => request("GET", "/cache-status"),
      clearCache: () => request("POST", "/cache/clear"),
    },
  };
}
