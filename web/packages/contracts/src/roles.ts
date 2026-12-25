import type { DesktopPage, DesktopPageQuery } from "./users";

export interface DesktopFieldGrant {
  field: string;
  viewPlaintext: boolean;
  viewMasked: boolean;
  edit: boolean;
  exportPlaintext: boolean;
}
export interface DesktopRoleGrant {
  resource: string;
  actions: string[];
  fields: DesktopFieldGrant[];
}
export interface DesktopManagedRole {
  id: string;
  editableFields: string[];
  isHighestAdministrator?: boolean;
  code?: string;
  name?: string;
  description?: string | null;
  requireMfa?: boolean;
  grants?: DesktopRoleGrant[];
}
export interface DesktopRoleCreate {
  code: string;
  name: string;
  description: string | null;
  requireMfa: boolean;
  grants: DesktopRoleGrant[];
}
export type DesktopRolePatch = Partial<Omit<DesktopRoleCreate, "code">>;
export interface DesktopRoleAccess {
  id?: string;
  editableFields: string[];
}
export interface DesktopPermissionField {
  name: string;
  label: string;
  canEdit: boolean;
  supportsMaskedView: boolean;
  supportsExport: boolean;
}
export interface DesktopPermissionResource {
  resource: string;
  name: string;
  targetService: string;
  type: string;
  lifecycle: string;
  origin: string;
  parentResource: string | null;
  actions: string[];
  fields: DesktopPermissionField[];
  mutationActions: string[];
  exportActions: string[];
  actionDefinitions?: Array<{
    name: string;
    label: string;
    endpoints: string[];
    isMutation: boolean;
    isExport: boolean;
  }> | null;
}
export interface DesktopDelegableGrant {
  roleId: string;
  resource: string;
  targetService: string;
  actions: string[];
  fields: DesktopFieldGrant[];
}
export interface DesktopPermissionCatalog {
  items: DesktopPermissionResource[];
  total: number;
  isHighestAdministrator: boolean;
  delegableGrants: DesktopDelegableGrant[];
}
/** Package fields can be omitted by server field projection. */
export interface DesktopPermissionModule {
  appId: string;
  name?: string;
  packageName?: string;
  version?: string;
  permissions?: string[];
  optionalPermissions?: string[];
  installed?: boolean;
  enabled?: boolean;
}
export interface DesktopRoles {
  list(query: DesktopPageQuery): Promise<DesktopPage<DesktopManagedRole>>;
  get(id: string): Promise<DesktopManagedRole>;
  createAccess(): Promise<DesktopRoleAccess>;
  editAccess(id: string): Promise<DesktopRoleAccess>;
  create(input: DesktopRoleCreate): Promise<{ id: string }>;
  update(id: string, input: DesktopRolePatch): Promise<{ id: string }>;
  remove(id: string): Promise<{ id: string }>;
  catalog(): Promise<DesktopPermissionCatalog>;
  modules(query: DesktopPageQuery): Promise<DesktopPage<DesktopPermissionModule>>;
}
export type DesktopRolesMethod = `roles.${keyof DesktopRoles}`;
