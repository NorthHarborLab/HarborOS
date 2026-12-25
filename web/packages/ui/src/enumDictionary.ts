import type {
  DesktopEnumDictionaries,
  DesktopEnumDictionary,
  DesktopEnumDictionaryEntry,
} from "@desktop/contracts";
import { desktopEnumDictionaries } from "@desktop/sdk";

const dictionaries = new WeakMap<
  DesktopEnumDictionaries,
  Map<string, Promise<DesktopEnumDictionary>>
>();

export function loadDesktopEnumDictionary(
  key: string,
  service = desktopEnumDictionaries(),
): Promise<DesktopEnumDictionary> {
  if (!service) return Promise.reject(new Error("桌面枚举字典客户端尚未初始化"));
  let cache = dictionaries.get(service);
  if (!cache) {
    cache = new Map();
    dictionaries.set(service, cache);
  }
  let pending = cache.get(key);
  if (!pending) {
    pending = service.get(key).catch((error) => {
      cache?.delete(key);
      throw error;
    });
    cache.set(key, pending);
  }
  return pending;
}

export function desktopEnumEntry(
  dictionary: DesktopEnumDictionary | undefined,
  value: unknown,
): DesktopEnumDictionaryEntry | undefined {
  if (value === undefined || value === null) return undefined;
  return dictionary?.items.find((item) => item.value === String(value));
}
