import type { createDesktopClient } from "@mistyberry/desktop-sdk";

export type DesktopClient = ReturnType<typeof createDesktopClient>;
export type JsonValue =
  | null
  | boolean
  | number
  | string
  | JsonValue[]
  | { [key: string]: JsonValue };
export interface LabField {
  key: string;
  label: string;
  initial: string;
  multiline?: boolean;
  required?: boolean;
}
export interface LabAction {
  id: string;
  label: string;
  description: string;
  apis: string[];
  fields?: LabField[];
  confirmation?: string;
  run(values: Record<string, string>): Promise<unknown> | unknown;
}
export interface LabResult {
  id: number;
  action: string;
  state: "passed" | "failed" | "event";
  time: string;
  detail: string;
}
export type RecordResult = (action: string, state: LabResult["state"], value: unknown) => void;
