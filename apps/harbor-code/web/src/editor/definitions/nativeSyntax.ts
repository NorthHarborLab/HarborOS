export type SyntaxLanguage = "csharp" | "python";
export interface SyntaxRequest {
  language: SyntaxLanguage;
  version: number;
  text: string;
}
export type LocalKind = "class" | "function" | "method" | "property" | "variable" | "parameter";
export interface LocalSymbol {
  name: string;
  kind: LocalKind;
  start: number;
  end: number;
  from: number;
  to: number;
  typeName?: string;
  owner?: number;
}
export interface SyntaxSnapshot {
  symbols: LocalSymbol[];
  issues: { start: number; end: number; message: string }[];
}
export type SyntaxResponse = { version: number; result: SyntaxSnapshot | null };
