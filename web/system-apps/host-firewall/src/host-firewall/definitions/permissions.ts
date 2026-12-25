export const FIREWALL_RESOURCE = "host.firewall" as const;
export const FIREWALL_ACTION_READ = "read" as const;
export const FIREWALL_ACTION_MANAGE = "manage" as const;

export const FIREWALL_PERMISSION_READ = `${FIREWALL_RESOURCE}/${FIREWALL_ACTION_READ}` as const;
export const FIREWALL_PERMISSION_MANAGE = `${FIREWALL_RESOURCE}/${FIREWALL_ACTION_MANAGE}` as const;
