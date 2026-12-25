import { expect, it } from "vitest";
import { parseAiSpeechSettings } from "./aiSpeechSettings";

const voices = [{ id: "zh_female_vv_uranus_bigtts", name: "Vivi 2.0" }];

it("preserves exact character quotes and explicit clearing without mutating inputs", () => {
  const input = { voices, pricing: { currency: "CNY", perThousandCharacters: "0.000000000001" } };
  expect(parseAiSpeechSettings(input)).toEqual(input);
  expect(parseAiSpeechSettings({ voices, clearPricing: true })).toEqual({
    voices,
    clearPricing: true,
  });
  expect(parseAiSpeechSettings({ voices, pricing: null })).toEqual({ voices, pricing: null });
  const parsed = parseAiSpeechSettings(input);
  parsed.voices[0]!.name = "修改名称";
  expect(voices[0]!.name).toBe("Vivi 2.0");
});

it.each([
  null,
  {},
  { voices: [] },
  { voices: [voices[0], voices[0]] },
  { voices: [{ id: "https://example.test/voice", name: "音色" }] },
  { voices: [{ id: "voice", name: " " }] },
  { voices, url: "https://example.test/" },
  { voices, clearPricing: "true" },
  { voices, clearPricing: true, pricing: { currency: "CNY", perThousandCharacters: "1" } },
  ...[1, "1e2", "-1", "0.0000000000001", "10000000000"].map((price) => ({
    voices,
    pricing: { currency: "CNY", perThousandCharacters: price },
  })),
  { voices, pricing: { currency: "EUR", perThousandCharacters: "1" } },
])("rejects ambiguous or unsafe speech settings %#", (input) => {
  expect(() => parseAiSpeechSettings(input)).toThrow(
    expect.objectContaining({ code: "INVALID_REQUEST", status: 400 }),
  );
});
