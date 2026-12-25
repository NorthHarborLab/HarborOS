import type { DesktopEnumDictionaries, DesktopEnumDictionariesMethod } from "@desktop/contracts";

const keyPattern = /^enum\.[a-z][a-z0-9.-]{0,94}$/;
let defaultService: DesktopEnumDictionaries | undefined;

export function bindDesktopEnumDictionaries(service: DesktopEnumDictionaries): void {
  defaultService = service;
}

export function desktopEnumDictionaries(): DesktopEnumDictionaries | undefined {
  return defaultService;
}

function invalid(): Error {
  return Object.assign(new Error("枚举字典请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

export function createEnumDictionariesClient(
  call: <T>(method: DesktopEnumDictionariesMethod, params: object) => Promise<T>,
): DesktopEnumDictionaries {
  return {
    get(key) {
      if (!keyPattern.test(key)) throw invalid();
      return call("enumDictionaries.get", { key });
    },
  };
}

export async function dispatchEnumDictionaries(
  method: string,
  raw: unknown,
  dictionaries?: DesktopEnumDictionaries,
): Promise<unknown> {
  if (!dictionaries)
    throw Object.assign(new Error("模块未提供枚举字典能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  if (method !== "enumDictionaries.get" || !raw || typeof raw !== "object" || Array.isArray(raw))
    throw invalid();
  const params = raw as Record<string, unknown>;
  if (
    Object.keys(params).length !== 1 ||
    typeof params.key !== "string" ||
    !keyPattern.test(params.key)
  )
    throw invalid();
  return dictionaries.get(params.key);
}
