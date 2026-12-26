import type { Client } from "./types";
export const resource = "host.gateway";
export async function gatewayPermissions(client: Pick<Client, "permissions">) {
  const [read, manage] = await Promise.all([
    client.permissions.can(resource, "read"),
    client.permissions.can(resource, "manage"),
  ]);
  return { read, manage };
}
