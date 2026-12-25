export interface DesktopEnumDictionaryEntry {
  value: string;
  label: string;
  color: "danger" | "info" | "neutral" | "primary" | "success" | "warning";
  description?: string | null;
}

export interface DesktopEnumDictionary {
  key: string;
  name: string;
  version: string;
  items: DesktopEnumDictionaryEntry[];
}

export interface DesktopEnumDictionaries {
  get(key: string): Promise<DesktopEnumDictionary>;
}

export type DesktopEnumDictionariesMethod = `enumDictionaries.${keyof DesktopEnumDictionaries}`;
