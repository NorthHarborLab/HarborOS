import { isEntityId } from "@desktop/contracts";
import type {
  DesktopBucketCopyInput,
  DesktopBucketEntriesQuery,
  DesktopBuckets,
  DesktopBucketsMethod,
  DesktopBucketUploadInput,
} from "@desktop/contracts";

const versionPattern = /^[1-9][0-9]{0,18}$/;
const maximumVersion = "9223372036854775807";
const bucketKeyPattern = /^[a-z0-9][a-z0-9-]{1,79}$/;

function invalid(message = "逻辑桶操作请求参数无效"): Error {
  return Object.assign(new Error(message), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function text(value: unknown, max: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > max) throw invalid();
  return value.trim();
}

function bucketKey(value: unknown): string {
  const result = text(value, 80);
  if (!bucketKeyPattern.test(result)) throw invalid("逻辑桶代码格式无效");
  return result;
}

function id(value: unknown): string {
  const result = text(value, 36);
  if (!isEntityId(result)) throw invalid("条目标识无效");
  return result;
}

function optionalId(value: unknown): string | null | undefined {
  if (value === undefined || value === null || value === "") return value === "" ? null : value;
  return id(value);
}

function idList(value: unknown, max = 500): string[] {
  if (!Array.isArray(value) || value.length < 1 || value.length > max) throw invalid();
  return value.map((item) => id(item));
}

function version(value: unknown): string {
  const result = text(value, 19);
  if (
    !versionPattern.test(result) ||
    (result.length === maximumVersion.length && result > maximumVersion)
  )
    throw invalid("并发版本无效");
  return result;
}

function integer(value: unknown, min: number, max: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < min || (value as number) > max)
    throw invalid();
  return value as number;
}

function boolean(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}

function relativePath(value: unknown): string | null | undefined {
  if (value === undefined || value === null || value === "") return value === "" ? null : value;
  const result = text(value, 1024);
  if (
    /[\0\r\n\\]/.test(result) ||
    result.startsWith("/") ||
    result.split("/").some((part) => !part || part === "." || part === "..")
  )
    throw invalid("上传相对路径无效");
  return result;
}

export async function dispatchBuckets(
  method: DesktopBucketsMethod,
  raw: unknown,
  capability?: DesktopBuckets,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明逻辑桶存储能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "buckets.list":
      exact(params, []);
      return capability.list();
    case "buckets.listEntries": {
      exact(params, ["query"]);
      const source = record(params.query);
      exact(source, [
        "bucketKey",
        "parentId",
        "search",
        "kind",
        "sortBy",
        "sortOrder",
        "page",
        "pageSize",
      ]);
      const query: DesktopBucketEntriesQuery = {
        bucketKey: bucketKey(source.bucketKey),
      };
      if (source.parentId !== undefined) query.parentId = optionalId(source.parentId) ?? null;
      if (source.search !== undefined && source.search !== "") {
        if (typeof source.search !== "string" || source.search.length > 256) throw invalid();
        query.search = source.search;
      }
      if (source.kind !== undefined) {
        if (source.kind !== "file" && source.kind !== "folder") throw invalid();
        query.kind = source.kind;
      }
      if (source.sortBy !== undefined) {
        if (!["name", "size", "updatedAt", "kind"].includes(String(source.sortBy))) throw invalid();
        query.sortBy = source.sortBy as DesktopBucketEntriesQuery["sortBy"];
      }
      if (source.sortOrder !== undefined) {
        if (source.sortOrder !== "asc" && source.sortOrder !== "desc") throw invalid();
        query.sortOrder = source.sortOrder;
      }
      if (source.page !== undefined) query.page = integer(source.page, 1, 1_000_000);
      if (source.pageSize !== undefined) query.pageSize = integer(source.pageSize, 1, 200);
      return capability.listEntries(query);
    }
    case "buckets.tree":
      exact(params, ["bucketKey", "parentId"]);
      return capability.tree(bucketKey(params.bucketKey), optionalId(params.parentId) ?? null);
    case "buckets.stat":
      exact(params, ["bucketKey", "entryId"]);
      return capability.stat(bucketKey(params.bucketKey), id(params.entryId));
    case "buckets.createFolder":
      exact(params, ["bucketKey", "parentId", "name"]);
      return capability.createFolder(
        bucketKey(params.bucketKey),
        optionalId(params.parentId) ?? null,
        text(params.name, 255),
      );
    case "buckets.upload": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["bucketKey", "parentId", "file", "name", "relativePath"]);
      if (!(source.file instanceof Blob)) throw invalid("上传内容必须是文件或二进制对象");
      const input: DesktopBucketUploadInput = {
        bucketKey: bucketKey(source.bucketKey),
        parentId: optionalId(source.parentId) ?? null,
        file: source.file,
        ...(source.name === undefined ? {} : { name: text(source.name, 255) }),
        ...(source.relativePath === undefined
          ? {}
          : { relativePath: relativePath(source.relativePath) ?? null }),
      };
      return capability.upload(input);
    }
    case "buckets.readText":
      exact(params, ["bucketKey", "entryId"]);
      return capability.readText(bucketKey(params.bucketKey), id(params.entryId));
    case "buckets.writeText":
      exact(params, ["bucketKey", "entryId", "content", "version"]);
      if (typeof params.content !== "string" || params.content.length > 2 * 1024 * 1024)
        throw invalid("在线文本内容不能超过 2 MiB");
      return capability.writeText(
        bucketKey(params.bucketKey),
        id(params.entryId),
        params.content,
        version(params.version),
      );
    case "buckets.readBlob":
      exact(params, ["bucketKey", "entryId"]);
      return capability.readBlob(bucketKey(params.bucketKey), id(params.entryId));
    case "buckets.createMediaTicket":
      exact(params, ["bucketKey", "entryId"]);
      return capability.createMediaTicket(bucketKey(params.bucketKey), id(params.entryId));
    case "buckets.createDownloadTicket":
      exact(params, ["bucketKey", "entryIds"]);
      return capability.createDownloadTicket(bucketKey(params.bucketKey), idList(params.entryIds));
    case "buckets.download":
      exact(params, ["bucketKey", "entryIds"]);
      return capability.download(bucketKey(params.bucketKey), idList(params.entryIds));
    case "buckets.rename":
      exact(params, ["bucketKey", "entryId", "name", "version"]);
      return capability.rename(
        bucketKey(params.bucketKey),
        id(params.entryId),
        text(params.name, 255),
        version(params.version),
      );
    case "buckets.move":
      exact(params, ["bucketKey", "entryIds", "targetParentId"]);
      return capability.move(
        bucketKey(params.bucketKey),
        idList(params.entryIds),
        optionalId(params.targetParentId) ?? null,
      );
    case "buckets.copy": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, [
        "bucketKey",
        "entryId",
        "targetParentId",
        "name",
        "version",
        "targetBucketKey",
      ]);
      const input: DesktopBucketCopyInput = {
        bucketKey: bucketKey(source.bucketKey),
        entryId: id(source.entryId),
        targetParentId: optionalId(source.targetParentId) ?? null,
        name: source.name === undefined || source.name === null ? null : text(source.name, 255),
        version: version(source.version),
        targetBucketKey:
          source.targetBucketKey === undefined || source.targetBucketKey === null
            ? null
            : bucketKey(source.targetBucketKey),
      };
      return capability.copy(input);
    }
    case "buckets.remove":
      exact(params, ["bucketKey", "entryIds", "recursive"]);
      return capability.remove(
        bucketKey(params.bucketKey),
        idList(params.entryIds),
        params.recursive === undefined ? undefined : boolean(params.recursive),
      );
    case "buckets.createShareLink":
      exact(params, ["bucketKey", "entryId", "expiresInSeconds"]);
      return capability.createShareLink(
        bucketKey(params.bucketKey),
        id(params.entryId),
        params.expiresInSeconds === undefined
          ? undefined
          : integer(params.expiresInSeconds, 1, 86_400),
      );
    default:
      throw invalid();
  }
}
