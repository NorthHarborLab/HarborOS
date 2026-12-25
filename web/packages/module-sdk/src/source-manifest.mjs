import Ajv from "ajv";
import { printParseErrorCode, parse, visit } from "jsonc-parser";
import { validateManifest } from "./manifest.mjs";

const text = { type: "string" };
const boolean = { type: "boolean" };
const size = {
  type: "object",
  additionalProperties: false,
  required: ["width", "height"],
  properties: { width: { type: "integer" }, height: { type: "integer" } },
};

export const desktopPackageSchema = {
  $schema: "http://json-schema.org/draft-07/schema#",
  type: "object",
  additionalProperties: false,
  required: [
    "id",
    "packageName",
    "name",
    "description",
    "icon",
    "version",
    "entry",
    "protocolVersion",
    "permissions",
    "defaultSize",
    "minSize",
  ],
  properties: {
    id: text,
    packageName: text,
    name: text,
    description: text,
    icon: text,
    version: text,
    entry: text,
    protocolVersion: { const: 1 },
    permissions: { type: "array", items: text },
    optionalPermissions: { type: "array", items: text },
    permissionMode: { enum: ["all", "any"] },
    defaultSize: size,
    minSize: size,
    notificationScope: { enum: ["module", "inbox"] },
    personalProfile: { enum: ["read", "edit"] },
    menuId: text,
    auditManagement: { enum: ["person"] },
    identityAdministration: { enum: ["security"] },
    notificationManagement: { enum: ["channels"] },
    storageManagement: { enum: ["local-files", "object-storage"] },
    bucketStorage: { enum: ["app-dir", "full"] },
    foundationManagement: {
      enum: ["permissions"],
    },
    aiManagement: {
      enum: ["settings", "playground", "invocations", "jobs"],
    },
    selfService: boolean,
    systemStatus: boolean,
    userManagement: boolean,
    permissionManagement: boolean,
    scheduledTaskManagement: boolean,
    secretManagement: boolean,
    hostServices: boolean,
    hostPackages: boolean,
    hostFirewall: boolean,
    hostLadder: boolean,
    hostTerminal: boolean,
    hostDocker: boolean,
    widgets: {
      type: "array",
      maxItems: 16,
      items: {
        type: "object",
        additionalProperties: false,
        required: ["id", "name", "icon", "minSize", "defaultSize", "maxSize"],
        properties: {
          id: text,
          name: text,
          icon: text,
          contentOnly: boolean,
          snapToGrid: boolean,
          popover: size,
          ...Object.fromEntries(
            ["minSize", "defaultSize", "maxSize"].map((key) => [
              key,
              {
                type: "object",
                additionalProperties: false,
                required: ["columns", "rows"],
                properties: { columns: { type: "integer" }, rows: { type: "integer" } },
              },
            ]),
          ),
        },
      },
    },
    hostMonitor: boolean,
    hostPorts: boolean,
    hostGateway: boolean,
    hostLogs: boolean,
    hostBackup: boolean,
    hostDisks: boolean,
    devWorkbench: boolean,
    devEditor: boolean,
    devDatabase: boolean,
    devApiClient: boolean,
    hostSftp: boolean,
  },
};

const schemaValidator = new Ajv({ allErrors: true, strict: true }).compile(desktopPackageSchema);

export function parseSourceManifest(source, filename = "desktop-package.jsonc") {
  const errors = [];
  const value = parse(source, errors, { allowTrailingComma: false, disallowComments: false });
  if (errors.length) {
    const details = errors
      .map((error) => `${printParseErrorCode(error.error)} at offset ${error.offset}`)
      .join(", ");
    throw new Error(`${filename} is invalid JSONC: ${details}`);
  }
  const objects = [];
  let duplicate;
  visit(source, {
    onObjectBegin: () => objects.push(new Set()),
    onObjectProperty: (name) => {
      const keys = objects.at(-1);
      if (keys?.has(name)) duplicate ??= name;
      keys?.add(name);
    },
    onObjectEnd: () => objects.pop(),
  });
  if (duplicate) throw new Error(`${filename} is invalid JSONC: DuplicateObjectKey ${duplicate}`);
  if (!schemaValidator(value)) {
    const details = (schemaValidator.errors ?? [])
      .map((error) => `${error.instancePath || "/"} ${error.message}`)
      .join(", ");
    throw new Error(`${filename} does not match the desktop package schema: ${details}`);
  }
  return validateManifest(value);
}
