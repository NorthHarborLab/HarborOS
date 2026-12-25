import type {
  DesktopFeedback,
  DesktopMessageButton,
  DesktopMessageButtonVariant,
  DesktopMessageOptions,
  DesktopMessageResult,
  DesktopMessageType,
  DesktopTipOptions,
  DesktopTipType,
} from "@desktop/contracts";

const messageTypes = new Set<DesktopMessageType>([
  "info",
  "success",
  "warning",
  "error",
  "failed",
  "question",
]);
const tipTypes = new Set<DesktopTipType>(["info", "success", "warning", "error", "failed"]);
const buttonVariants = new Set<DesktopMessageButtonVariant>(["primary", "secondary", "danger"]);

export function parseMessageOptions(value: unknown): DesktopMessageOptions {
  const input = record(value);
  exactKeys(input, ["type", "title", "content", "buttons"]);
  const type = optionalEnum(input.type, messageTypes, "type") ?? "info";
  const title = optionalText(input.title, "title", 100);
  const content = text(input.content, "content", 2_000);
  const buttons = input.buttons === undefined ? undefined : parseButtons(input.buttons);
  return { type, ...(title ? { title } : {}), content, ...(buttons ? { buttons } : {}) };
}

export function parseTipOptions(value: unknown): DesktopTipOptions {
  const input = record(value);
  exactKeys(input, ["type", "content", "durationMs", "icon"]);
  const type = optionalEnum(input.type, tipTypes, "type") ?? "info";
  const content = text(input.content, "content", 500);
  const durationMs = optionalInteger(input.durationMs, "durationMs", 1_000, 30_000);
  const icon = input.icon === undefined ? true : boolean(input.icon, "icon");
  return { type, content, ...(durationMs ? { durationMs } : {}), icon };
}

export async function dispatchFeedback(
  method: "feedback.message" | "feedback.tip",
  raw: unknown,
  feedback: DesktopFeedback | undefined,
): Promise<DesktopMessageResult | void> {
  if (!feedback)
    throw Object.assign(new Error("Desktop capability is unavailable"), {
      code: "NOT_SUPPORTED",
    });
  if (method === "feedback.message") return feedback.message(parseMessageOptions(raw));
  return feedback.tip(parseTipOptions(raw));
}

function parseButtons(value: unknown): DesktopMessageButton[] {
  if (!Array.isArray(value) || value.length === 0 || value.length > 5)
    throw invalid("buttons must contain between 1 and 5 items");
  const ids = new Set<string>();
  let autofocus = 0;
  return value.map((value) => {
    const input = record(value);
    exactKeys(input, ["id", "label", "variant", "autofocus"]);
    const id = identifier(input.id, "button.id");
    if (ids.has(id)) throw invalid("button ids must be unique");
    ids.add(id);
    const label = text(input.label, "button.label", 40);
    const variant = optionalEnum(input.variant, buttonVariants, "button.variant");
    const auto = input.autofocus === undefined ? undefined : boolean(input.autofocus, "autofocus");
    if (auto && ++autofocus > 1) throw invalid("only one button can autofocus");
    return {
      id,
      label,
      ...(variant ? { variant } : {}),
      ...(auto !== undefined ? { autofocus: auto } : {}),
    };
  });
}

function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw invalid("feedback options must be an object");
  return value as Record<string, unknown>;
}

function exactKeys(input: Record<string, unknown>, allowed: string[]): void {
  if (Object.keys(input).some((key) => !allowed.includes(key)))
    throw invalid("feedback options contain unsupported fields");
}

function text(value: unknown, name: string, maximum: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > maximum)
    throw invalid(`${name} must contain between 1 and ${maximum} characters`);
  return value.trim();
}

function optionalText(value: unknown, name: string, maximum: number): string | undefined {
  if (value === undefined) return undefined;
  return text(value, name, maximum);
}

function identifier(value: unknown, name: string): string {
  const result = text(value, name, 64);
  if (!/^[A-Za-z0-9][A-Za-z0-9._:-]*$/.test(result))
    throw invalid(`${name} contains invalid characters`);
  return result;
}

function optionalEnum<T extends string>(
  value: unknown,
  values: Set<T>,
  name: string,
): T | undefined {
  if (value === undefined) return undefined;
  if (typeof value !== "string" || !values.has(value as T)) throw invalid(`${name} is invalid`);
  return value as T;
}

function optionalInteger(
  value: unknown,
  name: string,
  minimum: number,
  maximum: number,
): number | undefined {
  if (value === undefined) return undefined;
  if (!Number.isSafeInteger(value) || Number(value) < minimum || Number(value) > maximum)
    throw invalid(`${name} must be between ${minimum} and ${maximum}`);
  return Number(value);
}

function boolean(value: unknown, name: string): boolean {
  if (typeof value !== "boolean") throw invalid(`${name} must be a boolean`);
  return value;
}

function invalid(message: string): Error {
  return Object.assign(new Error(message), { code: "INVALID_ARGUMENT" });
}
