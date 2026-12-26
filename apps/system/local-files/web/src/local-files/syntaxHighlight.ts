export type HighlightLanguage =
  | "csharp"
  | "python"
  | "shell"
  | "typescript"
  | "javascript"
  | "vue"
  | "json"
  | "jsonc"
  | "xml"
  | "html"
  | "css"
  | "yaml"
  | "toml"
  | "ini"
  | "markdown"
  | "sql"
  | "dockerfile"
  | "rust"
  | "go"
  | "java"
  | "cpp"
  | "plaintext";

export type TokenKind =
  | "plain"
  | "keyword"
  | "string"
  | "comment"
  | "number"
  | "type"
  | "property"
  | "tag"
  | "attr"
  | "operator"
  | "punctuation"
  | "variable"
  | "decorator";

export interface HighlightToken {
  kind: TokenKind;
  text: string;
}

export interface HighlightedLine {
  lineNumber: number;
  tokens: HighlightToken[];
}

export interface HighlightOptions {
  maxLineLength?: number;
}

export const DEFAULT_MAX_HIGHLIGHT_LINE_LENGTH = 2000;

/**
 * Dual-mode Windows 11 Fluent semantic CSS color expressions for each token kind.
 * Uses only theme CSS variables so both Light Mica and Dark Neutral Mica remain high-contrast.
 */
export const TOKEN_COLOR_VARS: Readonly<Record<TokenKind, string>> = {
  plain: "var(--text)",
  keyword: "color-mix(in srgb, var(--info) 62%, var(--danger))",
  string: "color-mix(in srgb, var(--success) 82%, var(--warning))",
  comment: "var(--text-subtle)",
  number: "color-mix(in srgb, var(--warning) 72%, var(--danger))",
  type: "color-mix(in srgb, var(--info) 58%, var(--success))",
  property: "var(--accent-text)",
  tag: "var(--info)",
  attr: "color-mix(in srgb, var(--info) 55%, var(--warning))",
  operator: "var(--text-muted)",
  punctuation: "var(--text-muted)",
  variable: "color-mix(in srgb, var(--danger) 72%, var(--warning))",
  decorator: "var(--warning)",
};

const LANGUAGE_ALIASES: Readonly<Record<string, HighlightLanguage>> = {
  cs: "csharp",
  csharp: "csharp",
  "c#": "csharp",
  dotnet: "csharp",
  py: "python",
  python: "python",
  python3: "python",
  sh: "shell",
  bash: "shell",
  zsh: "shell",
  fish: "shell",
  shell: "shell",
  console: "shell",
  ps1: "shell",
  powershell: "shell",
  ts: "typescript",
  tsx: "typescript",
  mts: "typescript",
  cts: "typescript",
  typescript: "typescript",
  js: "javascript",
  jsx: "javascript",
  mjs: "javascript",
  cjs: "javascript",
  javascript: "javascript",
  vue: "vue",
  json: "json",
  jsonl: "json",
  ndjson: "json",
  jsonc: "jsonc",
  json5: "jsonc",
  xml: "xml",
  svg: "xml",
  xaml: "xml",
  plist: "xml",
  csproj: "xml",
  slnx: "xml",
  props: "xml",
  targets: "xml",
  html: "html",
  htm: "html",
  css: "css",
  scss: "css",
  less: "css",
  yaml: "yaml",
  yml: "yaml",
  toml: "toml",
  ini: "ini",
  conf: "ini",
  cfg: "ini",
  properties: "ini",
  systemd: "ini",
  service: "ini",
  env: "ini",
  dotenv: "ini",
  md: "markdown",
  mdx: "markdown",
  markdown: "markdown",
  sql: "sql",
  pgsql: "sql",
  postgresql: "sql",
  sqlite: "sql",
  mysql: "sql",
  dockerfile: "dockerfile",
  docker: "dockerfile",
  containerfile: "dockerfile",
  rs: "rust",
  rust: "rust",
  go: "go",
  golang: "go",
  java: "java",
  kt: "java",
  kts: "java",
  kotlin: "java",
  c: "cpp",
  h: "cpp",
  cpp: "cpp",
  "c++": "cpp",
  cc: "cpp",
  cxx: "cpp",
  hpp: "cpp",
  text: "plaintext",
  txt: "plaintext",
  plain: "plaintext",
  plaintext: "plaintext",
  log: "plaintext",
};

export function normalizeHighlightLanguage(raw: string | null | undefined): HighlightLanguage {
  if (!raw) return "plaintext";
  const cleaned = raw.trim().toLowerCase().replace(/^\./, "");
  return LANGUAGE_ALIASES[cleaned] ?? "plaintext";
}

function makeSet(words: string): ReadonlySet<string> {
  return new Set(words.split(/\s+/).filter(Boolean));
}

const CSHARP_KEYWORDS = makeSet(
  "abstract as async await base break case catch checked class const continue default delegate do else enum event explicit extern false finally fixed for foreach get goto if implicit in init interface internal is lock namespace new null operator out override params partial private protected public readonly record ref required return scoped sealed set sizeof stackalloc static struct switch this throw true try typeof unchecked unsafe using value var virtual volatile when where while yield",
);
const CSHARP_TYPES = makeSet(
  "bool byte char decimal double dynamic float int long nint nuint object sbyte short string uint ulong ushort void Guid DateTime DateTimeOffset TimeSpan CancellationToken Task ValueTask IEnumerable IReadOnlyList IReadOnlyCollection IReadOnlyDictionary List Dictionary HashSet",
);

const PYTHON_KEYWORDS = makeSet(
  "False None True and as assert async await break class continue def del elif else except finally for from global if import in is lambda match nonlocal not or pass raise return self cls try while with yield case",
);
const PYTHON_TYPES = makeSet(
  "bool bytes complex dict float frozenset int list object range set slice str tuple type Any Callable Dict Iterable List Optional Sequence Set Tuple Union",
);

const TS_JS_KEYWORDS = makeSet(
  "as async await break case catch class const continue debugger declare default delete do else enum export extends false finally for from function get if implements import in infer instanceof interface is keyof let module namespace never new null of package private protected public readonly return satisfies set static super switch symbol this throw true try type typeof undefined var void while with yield",
);
const TS_JS_TYPES = makeSet(
  "Array Boolean BigInt Date Error Function Map Number Object Promise Readonly ReadonlyArray Record Partial Pick Omit Required ReturnType Set String Symbol Uint8Array unknown any boolean bigint number object string",
);

const SHELL_KEYWORDS = makeSet(
  "case cd coproc declare do done echo elif else esac eval exec exit export false fi for function getopts hash history if in jobs kill let local logout mapfile printf pwd read readarray readonly return select set shift shopt source sudo test then time times trap true type typeset ulimit umask unalias unset until wait while",
);

const RUST_KEYWORDS = makeSet(
  "Self as async await break const continue crate dyn else enum extern false fn for if impl in let loop match mod move mut pub ref return self static struct super trait true type unsafe use where while",
);
const RUST_TYPES = makeSet(
  "bool char f32 f64 i8 i16 i32 i64 i128 isize str u8 u16 u32 u64 u128 usize Box Cow HashMap HashSet Option Path PathBuf Rc Result String Vec Arc",
);

const GO_KEYWORDS = makeSet(
  "break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var true false nil iota",
);
const GO_TYPES = makeSet(
  "any bool byte comparable complex64 complex128 error float32 float64 int int8 int16 int32 int64 rune string uint uint8 uint16 uint32 uint64 uintptr",
);

const JAVA_KEYWORDS = makeSet(
  "abstract assert break case catch class const continue default do else enum exports extends false final finally for fun goto if implements import in instanceof interface internal lateinit native new null object open operator override package private protected public record return sealed static strictfp super suspend switch synchronized this throw throws transient true try val var volatile when while yield",
);
const JAVA_TYPES = makeSet(
  "boolean byte char double float int long short void Boolean Byte Character Double Float Integer Long Object Optional List Map Set Stream String Unit Any Int",
);

const CPP_KEYWORDS = makeSet(
  "alignas alignof and auto break case catch class compl const consteval constexpr constinit const_cast continue co_await co_return co_yield decltype default delete do else enum explicit export extern false final for friend goto if inline mutable namespace new noexcept not nullptr operator or override private protected public register reinterpret_cast requires return sizeof static static_assert static_cast struct switch template this thread_local throw true try typedef typeid typename union using virtual volatile while",
);
const CPP_TYPES = makeSet(
  "bool char char8_t char16_t char32_t double float int long ptrdiff_t short signed size_t ssize_t int8_t int16_t int32_t int64_t uint8_t uint16_t uint32_t uint64_t unsigned void wchar_t string string_view vector map unordered_map unique_ptr shared_ptr optional",
);

const SQL_KEYWORDS = makeSet(
  "add alter and as asc between by case cast check coalesce collate column commit constraint create cross current_date current_timestamp database default delete desc distinct drop else end exists explain false foreign from full grant group having if ilike in index inner insert intersect into is join key left like limit lock not null offset on only or order outer over partition primary references rename replace returning revoke right rollback row rows schema select set table then to transaction trigger true truncate union unique update using values view when where window with",
);
const SQL_TYPES = makeSet(
  "bigint bigserial bit blob boolean bytea char character clob date datetime decimal double float int integer interval json jsonb numeric nvarchar real serial smallint text time timestamp timestamptz uuid varchar vector xml",
);

const DOCKERFILE_INSTRUCTIONS = makeSet(
  "ADD ARG AS CMD COPY ENTRYPOINT ENV EXPOSE FROM HEALTHCHECK LABEL MAINTAINER ONBUILD RUN SHELL STOPSIGNAL USER VOLUME WORKDIR",
);

const YAML_KEYWORDS = makeSet("true false null yes no on off True False Null TRUE FALSE NULL ~");

interface ScannerState {
  blockCommentEnd: string | null;
  multilineQuote: string | null;
  inXmlTag: boolean;
  xmlComment: boolean;
  xmlCdata: boolean;
  vueSection: "root" | "template" | "script" | "style";
  cssDepth: number;
  mdFence: string | null;
  mdFenceLang: HighlightLanguage;
}

function createInitialState(): ScannerState {
  return {
    blockCommentEnd: null,
    multilineQuote: null,
    inXmlTag: false,
    xmlComment: false,
    xmlCdata: false,
    vueSection: "root",
    cssDepth: 0,
    mdFence: null,
    mdFenceLang: "plaintext",
  };
}

class LineEmitter {
  readonly tokens: HighlightToken[] = [];

  push(kind: TokenKind, text: string): void {
    if (!text) return;
    const prev = this.tokens[this.tokens.length - 1];
    if (prev && prev.kind === kind) {
      prev.text += text;
    } else {
      this.tokens.push({ kind, text });
    }
  }
}

function isIdentStart(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return (code >= 65 && code <= 90) || (code >= 97 && code <= 122) || code === 95 || code === 36;
}

function isIdentPart(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return (
    (code >= 65 && code <= 90) ||
    (code >= 97 && code <= 122) ||
    (code >= 48 && code <= 57) ||
    code === 95 ||
    code === 36
  );
}

function isDigit(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return code >= 48 && code <= 57;
}

function isHexDigit(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return (code >= 48 && code <= 57) || (code >= 65 && code <= 70) || (code >= 97 && code <= 102);
}

function isWhitespace(ch: string): boolean {
  return ch === " " || ch === "\t" || ch === "\r" || ch === "\f" || ch === "\v";
}

function safeCapIndex(line: string, maxLen: number): number {
  if (line.length <= maxLen) return line.length;
  const code = line.charCodeAt(maxLen - 1);
  if (code >= 0xd800 && code <= 0xdbff) {
    return maxLen - 1;
  }
  return maxLen;
}

function scanNumber(line: string, start: number): number {
  let i = start;
  const len = line.length;
  if (line[i] === "0" && i + 1 < len) {
    const next = line[i + 1]!;
    if (next === "x" || next === "X") {
      i += 2;
      while (i < len && (isHexDigit(line[i]!) || line[i] === "_")) i++;
    } else if (next === "b" || next === "B") {
      i += 2;
      while (i < len && (line[i] === "0" || line[i] === "1" || line[i] === "_")) i++;
    } else if (next === "o" || next === "O") {
      i += 2;
      while (i < len && ((line[i]! >= "0" && line[i]! <= "7") || line[i] === "_")) i++;
    }
  }
  if (i === start) {
    while (i < len && (isDigit(line[i]!) || line[i] === "_")) i++;
    if (i < len && line[i] === "." && i + 1 < len && isDigit(line[i + 1]!)) {
      i++;
      while (i < len && (isDigit(line[i]!) || line[i] === "_")) i++;
    }
    if (i < len && (line[i] === "e" || line[i] === "E")) {
      let exp = i + 1;
      if (exp < len && (line[exp] === "+" || line[exp] === "-")) exp++;
      if (exp < len && isDigit(line[exp]!)) {
        i = exp;
        while (i < len && (isDigit(line[i]!) || line[i] === "_")) i++;
      }
    }
  }
  while (i < len && isIdentPart(line[i]!)) i++;
  return i;
}

function scanQuotedString(
  line: string,
  start: number,
  quote: string,
  allowEscape = true,
): {
  end: number;
  closed: boolean;
} {
  let i = start + quote.length;
  const len = line.length;
  while (i < len) {
    if (allowEscape && line[i] === "\\") {
      i += 2;
      continue;
    }
    if (line.startsWith(quote, i)) {
      return { end: i + quote.length, closed: true };
    }
    i++;
  }
  return { end: len, closed: false };
}

interface CodeLangSpec {
  keywords: ReadonlySet<string>;
  types: ReadonlySet<string>;
  caseInsensitiveKeywords?: boolean;
  lineComment?: string;
  altLineComment?: string;
  blockComment?: boolean;
  tripleQuotes?: boolean;
  backtickStrings?: boolean;
  rawCsharpStrings?: boolean;
  rustSyntax?: boolean;
  csharpAttributes?: boolean;
  cppPreprocessor?: boolean;
  atDecorators?: boolean;
  sqlVariables?: boolean;
  shellVariables?: boolean;
}

const CODE_SPECS: Readonly<Record<string, CodeLangSpec>> = {
  csharp: {
    keywords: CSHARP_KEYWORDS,
    types: CSHARP_TYPES,
    lineComment: "//",
    blockComment: true,
    tripleQuotes: true,
    rawCsharpStrings: true,
    csharpAttributes: true,
  },
  python: {
    keywords: PYTHON_KEYWORDS,
    types: PYTHON_TYPES,
    lineComment: "#",
    tripleQuotes: true,
    atDecorators: true,
  },
  typescript: {
    keywords: TS_JS_KEYWORDS,
    types: TS_JS_TYPES,
    lineComment: "//",
    blockComment: true,
    backtickStrings: true,
    atDecorators: true,
  },
  javascript: {
    keywords: TS_JS_KEYWORDS,
    types: TS_JS_TYPES,
    lineComment: "//",
    blockComment: true,
    backtickStrings: true,
    atDecorators: true,
  },
  rust: {
    keywords: RUST_KEYWORDS,
    types: RUST_TYPES,
    lineComment: "//",
    blockComment: true,
    rustSyntax: true,
  },
  go: {
    keywords: GO_KEYWORDS,
    types: GO_TYPES,
    lineComment: "//",
    blockComment: true,
    backtickStrings: true,
  },
  java: {
    keywords: JAVA_KEYWORDS,
    types: JAVA_TYPES,
    lineComment: "//",
    blockComment: true,
    tripleQuotes: true,
    atDecorators: true,
  },
  cpp: {
    keywords: CPP_KEYWORDS,
    types: CPP_TYPES,
    lineComment: "//",
    blockComment: true,
    cppPreprocessor: true,
  },
  sql: {
    keywords: SQL_KEYWORDS,
    types: SQL_TYPES,
    caseInsensitiveKeywords: true,
    lineComment: "--",
    blockComment: true,
    backtickStrings: true,
    sqlVariables: true,
  },
};

const MULTI_CHAR_OPERATORS = [
  "===",
  "!==",
  ">>=",
  "<<=",
  "...",
  "??=",
  "=>",
  "->",
  "::",
  "==",
  "!=",
  "<=",
  ">=",
  "&&",
  "||",
  "??",
  "?.",
  "+=",
  "-=",
  "*=",
  "/=",
  "%=",
  "<<",
  ">>",
  "<>",
  ":=",
];

const SINGLE_OPERATORS = new Set([
  "+",
  "-",
  "*",
  "/",
  "%",
  "=",
  "<",
  ">",
  "!",
  "&",
  "|",
  "^",
  "~",
  "?",
]);
const PUNCTUATION_CHARS = new Set(["(", ")", "{", "}", "[", "]", ";", ",", ".", ":"]);

function tokenizeCodeLine(
  line: string,
  spec: CodeLangSpec,
  state: ScannerState,
  out: LineEmitter,
): void {
  const len = line.length;
  let i = 0;

  while (i < len) {
    if (state.blockCommentEnd) {
      const endIdx = line.indexOf(state.blockCommentEnd, i);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        return;
      }
      const closeEnd = endIdx + state.blockCommentEnd.length;
      out.push("comment", line.slice(i, closeEnd));
      state.blockCommentEnd = null;
      i = closeEnd;
      continue;
    }

    if (state.multilineQuote) {
      const quote = state.multilineQuote;
      const allowEscape = quote !== "`" && quote !== '"""' && quote !== "'''";
      let cursor = i;
      let closedAt = -1;
      while (cursor < len) {
        if (allowEscape && line[cursor] === "\\") {
          cursor += 2;
          continue;
        }
        if (line.startsWith(quote, cursor)) {
          closedAt = cursor + quote.length;
          break;
        }
        cursor++;
      }
      if (closedAt === -1) {
        out.push("string", line.slice(i));
        return;
      }
      out.push("string", line.slice(i, closedAt));
      state.multilineQuote = null;
      i = closedAt;
      continue;
    }

    const ch = line[i]!;

    if (isWhitespace(ch)) {
      let end = i + 1;
      while (end < len && isWhitespace(line[end]!)) end++;
      out.push("plain", line.slice(i, end));
      i = end;
      continue;
    }

    // Line-leading preprocessor or attribute patterns
    if (spec.cppPreprocessor && ch === "#") {
      const prefix = line.slice(0, i).trim();
      if (prefix.length === 0) {
        let end = i + 1;
        while (end < len && isWhitespace(line[end]!)) end++;
        while (end < len && isIdentPart(line[end]!)) end++;
        out.push("decorator", line.slice(i, end));
        i = end;
        continue;
      }
    }

    if (
      spec.rustSyntax &&
      ch === "#" &&
      (line[i + 1] === "[" || (line[i + 1] === "!" && line[i + 2] === "["))
    ) {
      const closeBracket = line.indexOf("]", i + 2);
      if (closeBracket !== -1) {
        out.push("decorator", line.slice(i, closeBracket + 1));
        i = closeBracket + 1;
        continue;
      }
    }

    if (spec.csharpAttributes && ch === "[" && line.slice(0, i).trim().length === 0) {
      let probe = i + 1;
      while (probe < len && isWhitespace(line[probe]!)) probe++;
      if (probe < len && isIdentStart(line[probe]!)) {
        const closeBracket = line.lastIndexOf("]");
        if (closeBracket > probe && line.slice(closeBracket + 1).trim().length === 0) {
          out.push("punctuation", "[");
          out.push("decorator", line.slice(i + 1, closeBracket));
          out.push("punctuation", "]");
          i = closeBracket + 1;
          continue;
        }
      }
    }

    // Comments
    if (spec.lineComment && line.startsWith(spec.lineComment, i)) {
      out.push("comment", line.slice(i));
      return;
    }
    if (spec.altLineComment && line.startsWith(spec.altLineComment, i)) {
      out.push("comment", line.slice(i));
      return;
    }
    if (spec.blockComment && line.startsWith("/*", i)) {
      const endIdx = line.indexOf("*/", i + 2);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        state.blockCommentEnd = "*/";
        return;
      }
      out.push("comment", line.slice(i, endIdx + 2));
      i = endIdx + 2;
      continue;
    }

    // Decorators (@Decorator)
    if (spec.atDecorators && ch === "@" && i + 1 < len && isIdentStart(line[i + 1]!)) {
      let end = i + 2;
      while (end < len && (isIdentPart(line[end]!) || line[end] === ".")) end++;
      out.push("decorator", line.slice(i, end));
      i = end;
      continue;
    }

    // SQL parameters (@param or :param)
    if (
      spec.sqlVariables &&
      (ch === "@" || (ch === ":" && line[i + 1] !== ":")) &&
      i + 1 < len &&
      isIdentStart(line[i + 1]!)
    ) {
      let end = i + 2;
      while (end < len && isIdentPart(line[end]!)) end++;
      out.push("variable", line.slice(i, end));
      i = end;
      continue;
    }

    // C# verbatim/interpolated string prefixes ($"...", @"...", $@"...", @$"""...""")
    if (spec.rawCsharpStrings && (ch === "$" || ch === "@")) {
      let p = i;
      while (p < len && (line[p] === "$" || line[p] === "@")) p++;
      if (line.startsWith('"""', p)) {
        const res = scanQuotedString(line, p, '"""', false);
        out.push("string", line.slice(i, res.end));
        if (!res.closed) state.multilineQuote = '"""';
        i = res.end;
        continue;
      }
      if (line[p] === '"') {
        const isVerbatim = line.slice(i, p).includes("@");
        if (isVerbatim) {
          let cursor = p + 1;
          let closed = false;
          while (cursor < len) {
            if (line[cursor] === '"' && line[cursor + 1] === '"') {
              cursor += 2;
              continue;
            }
            if (line[cursor] === '"') {
              cursor++;
              closed = true;
              break;
            }
            cursor++;
          }
          out.push("string", line.slice(i, cursor));
          if (!closed) state.multilineQuote = '"';
          i = cursor;
          continue;
        }
        const res = scanQuotedString(line, p, '"', true);
        out.push("string", line.slice(i, res.end));
        i = res.end;
        continue;
      }
    }

    // Python string prefixes (f"...", r'...', b"""...""", rf"...")
    if (
      spec.tripleQuotes &&
      !spec.rawCsharpStrings &&
      (ch === "f" ||
        ch === "F" ||
        ch === "r" ||
        ch === "R" ||
        ch === "b" ||
        ch === "B" ||
        ch === "u" ||
        ch === "U")
    ) {
      let p = i + 1;
      if (
        p < len &&
        (line[p] === "f" ||
          line[p] === "F" ||
          line[p] === "r" ||
          line[p] === "R" ||
          line[p] === "b" ||
          line[p] === "B")
      ) {
        p++;
      }
      if (line.startsWith('"""', p) || line.startsWith("'''", p)) {
        const q = line.slice(p, p + 3);
        const res = scanQuotedString(line, p, q, true);
        out.push("string", line.slice(i, res.end));
        if (!res.closed) state.multilineQuote = q;
        i = res.end;
        continue;
      }
      if (line[p] === '"' || line[p] === "'") {
        const q = line[p]!;
        const res = scanQuotedString(line, p, q, true);
        out.push("string", line.slice(i, res.end));
        i = res.end;
        continue;
      }
    }

    // Triple-quoted strings
    if (spec.tripleQuotes && (line.startsWith('"""', i) || line.startsWith("'''", i))) {
      const q = line.slice(i, i + 3);
      const res = scanQuotedString(line, i, q, false);
      out.push("string", line.slice(i, res.end));
      if (!res.closed) state.multilineQuote = q;
      i = res.end;
      continue;
    }

    // Backtick template/raw strings
    if (spec.backtickStrings && ch === "`") {
      const res = scanQuotedString(line, i, "`", !spec.sqlVariables);
      out.push("string", line.slice(i, res.end));
      if (!res.closed) state.multilineQuote = "`";
      i = res.end;
      continue;
    }

    // Rust lifetimes vs char literals ('a vs 'a')
    if (spec.rustSyntax && ch === "'") {
      if (i + 1 < len && isIdentStart(line[i + 1]!)) {
        let end = i + 2;
        while (end < len && isIdentPart(line[end]!)) end++;
        if (line[end] === "'" && end - i <= 3) {
          out.push("string", line.slice(i, end + 1));
          i = end + 1;
          continue;
        }
        out.push("type", line.slice(i, end));
        i = end;
        continue;
      }
    }

    // Standard single/double quoted strings
    if (ch === '"' || ch === "'") {
      const res = scanQuotedString(line, i, ch, true);
      out.push("string", line.slice(i, res.end));
      i = res.end;
      continue;
    }

    // Numbers
    if (isDigit(ch)) {
      const end = scanNumber(line, i);
      out.push("number", line.slice(i, end));
      i = end;
      continue;
    }

    // Identifiers, keywords, types, properties
    if (isIdentStart(ch)) {
      let end = i + 1;
      while (end < len && isIdentPart(line[end]!)) end++;
      const word = line.slice(i, end);
      const lookup = spec.caseInsensitiveKeywords ? word.toLowerCase() : word;

      const prevNonSpace = findPrevNonSpaceChar(line, i - 1);
      if (spec.rustSyntax && line[end] === "!") {
        out.push("decorator", line.slice(i, end + 1));
        i = end + 1;
        continue;
      }
      if (spec.keywords.has(lookup)) {
        out.push("keyword", word);
      } else if (spec.types.has(lookup)) {
        out.push("type", word);
      } else if (prevNonSpace === ".") {
        out.push("property", word);
      } else if (
        !spec.caseInsensitiveKeywords &&
        word.charCodeAt(0) >= 65 &&
        word.charCodeAt(0) <= 90
      ) {
        out.push("type", word);
      } else {
        out.push("plain", word);
      }
      i = end;
      continue;
    }

    // Multi-char operators
    let matchedOp: string | null = null;
    for (const op of MULTI_CHAR_OPERATORS) {
      if (line.startsWith(op, i)) {
        matchedOp = op;
        break;
      }
    }
    if (matchedOp) {
      out.push("operator", matchedOp);
      i += matchedOp.length;
      continue;
    }

    if (SINGLE_OPERATORS.has(ch)) {
      out.push("operator", ch);
      i++;
      continue;
    }

    if (PUNCTUATION_CHARS.has(ch)) {
      out.push("punctuation", ch);
      i++;
      continue;
    }

    out.push("plain", ch);
    i++;
  }
}

function findPrevNonSpaceChar(line: string, index: number): string | null {
  let i = index;
  while (i >= 0) {
    if (!isWhitespace(line[i]!)) return line[i]!;
    i--;
  }
  return null;
}

function tokenizeJsonLine(
  line: string,
  allowComments: boolean,
  state: ScannerState,
  out: LineEmitter,
): void {
  const len = line.length;
  let i = 0;

  while (i < len) {
    if (allowComments && state.blockCommentEnd) {
      const endIdx = line.indexOf("*/", i);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        return;
      }
      out.push("comment", line.slice(i, endIdx + 2));
      state.blockCommentEnd = null;
      i = endIdx + 2;
      continue;
    }

    const ch = line[i]!;
    if (isWhitespace(ch)) {
      let end = i + 1;
      while (end < len && isWhitespace(line[end]!)) end++;
      out.push("plain", line.slice(i, end));
      i = end;
      continue;
    }

    if (allowComments && line.startsWith("//", i)) {
      out.push("comment", line.slice(i));
      return;
    }
    if (allowComments && line.startsWith("/*", i)) {
      const endIdx = line.indexOf("*/", i + 2);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        state.blockCommentEnd = "*/";
        return;
      }
      out.push("comment", line.slice(i, endIdx + 2));
      i = endIdx + 2;
      continue;
    }

    if (ch === '"') {
      const res = scanQuotedString(line, i, '"', true);
      let look = res.end;
      while (look < len && isWhitespace(line[look]!)) look++;
      const isKey = look < len && line[look] === ":";
      out.push(isKey ? "property" : "string", line.slice(i, res.end));
      i = res.end;
      continue;
    }

    if (ch === "-" || isDigit(ch)) {
      if (ch === "-" && (i + 1 >= len || !isDigit(line[i + 1]!))) {
        out.push("operator", "-");
        i++;
        continue;
      }
      const start = i;
      if (ch === "-") i++;
      const end = scanNumber(line, i);
      out.push("number", line.slice(start, end));
      i = end;
      continue;
    }

    if (isIdentStart(ch)) {
      let end = i + 1;
      while (end < len && isIdentPart(line[end]!)) end++;
      const word = line.slice(i, end);
      if (word === "true" || word === "false" || word === "null") {
        out.push("keyword", word);
      } else {
        out.push("plain", word);
      }
      i = end;
      continue;
    }

    if (PUNCTUATION_CHARS.has(ch)) {
      out.push("punctuation", ch);
      i++;
      continue;
    }

    out.push("plain", ch);
    i++;
  }
}

function tokenizeXmlLine(
  line: string,
  state: ScannerState,
  out: LineEmitter,
  vueDirectives = false,
): void {
  const len = line.length;
  let i = 0;

  while (i < len) {
    if (state.xmlComment) {
      const endIdx = line.indexOf("-->", i);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        return;
      }
      out.push("comment", line.slice(i, endIdx + 3));
      state.xmlComment = false;
      i = endIdx + 3;
      continue;
    }

    if (state.xmlCdata) {
      const endIdx = line.indexOf("]]>", i);
      if (endIdx === -1) {
        out.push("string", line.slice(i));
        return;
      }
      out.push("string", line.slice(i, endIdx));
      out.push("punctuation", "]]>");
      state.xmlCdata = false;
      i = endIdx + 3;
      continue;
    }

    if (state.inXmlTag) {
      const ch = line[i]!;
      if (isWhitespace(ch)) {
        let end = i + 1;
        while (end < len && isWhitespace(line[end]!)) end++;
        out.push("plain", line.slice(i, end));
        i = end;
        continue;
      }
      if (line.startsWith("/>", i) || line.startsWith("?>", i)) {
        out.push("punctuation", line.slice(i, i + 2));
        state.inXmlTag = false;
        i += 2;
        continue;
      }
      if (ch === ">") {
        out.push("punctuation", ">");
        state.inXmlTag = false;
        i++;
        continue;
      }
      if (ch === "=") {
        out.push("operator", "=");
        i++;
        continue;
      }
      if (ch === '"' || ch === "'") {
        const res = scanQuotedString(line, i, ch, false);
        out.push("string", line.slice(i, res.end));
        i = res.end;
        continue;
      }
      let end = i;
      while (
        end < len &&
        !isWhitespace(line[end]!) &&
        line[end] !== "=" &&
        line[end] !== ">" &&
        line[end] !== "/" &&
        line[end] !== "?" &&
        line[end] !== '"' &&
        line[end] !== "'"
      ) {
        end++;
      }
      if (end > i) {
        const attrName = line.slice(i, end);
        const isDirective =
          vueDirectives &&
          (attrName.startsWith("v-") ||
            attrName.startsWith("@") ||
            attrName.startsWith(":") ||
            attrName.startsWith("#"));
        out.push(isDirective ? "decorator" : "attr", attrName);
        i = end;
        continue;
      }
      out.push("punctuation", ch);
      i++;
      continue;
    }

    if (line.startsWith("<!--", i)) {
      const endIdx = line.indexOf("-->", i + 4);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        state.xmlComment = true;
        return;
      }
      out.push("comment", line.slice(i, endIdx + 3));
      i = endIdx + 3;
      continue;
    }

    if (line.startsWith("<![CDATA[", i)) {
      out.push("punctuation", "<![CDATA[");
      i += 9;
      const endIdx = line.indexOf("]]>", i);
      if (endIdx === -1) {
        out.push("string", line.slice(i));
        state.xmlCdata = true;
        return;
      }
      out.push("string", line.slice(i, endIdx));
      out.push("punctuation", "]]>");
      i = endIdx + 3;
      continue;
    }

    if (line.startsWith("<!", i)) {
      const endIdx = line.indexOf(">", i + 2);
      if (endIdx === -1) {
        out.push("keyword", line.slice(i));
        return;
      }
      out.push("keyword", line.slice(i, endIdx + 1));
      i = endIdx + 1;
      continue;
    }

    if (vueDirectives && line.startsWith("{{", i)) {
      const closeIdx = line.indexOf("}}", i + 2);
      if (closeIdx !== -1) {
        out.push("punctuation", "{{");
        out.push("variable", line.slice(i + 2, closeIdx));
        out.push("punctuation", "}}");
        i = closeIdx + 2;
        continue;
      }
    }

    if (line[i] === "<") {
      let prefixLen = 1;
      if (line[i + 1] === "/" || line[i + 1] === "?") prefixLen = 2;
      const nameStart = i + prefixLen;
      let nameEnd = nameStart;
      while (
        nameEnd < len &&
        !isWhitespace(line[nameEnd]!) &&
        line[nameEnd] !== ">" &&
        line[nameEnd] !== "/" &&
        line[nameEnd] !== "?" &&
        line[nameEnd] !== "<"
      ) {
        nameEnd++;
      }
      if (nameEnd > nameStart) {
        out.push("punctuation", line.slice(i, nameStart));
        out.push("tag", line.slice(nameStart, nameEnd));
        state.inXmlTag = true;
        i = nameEnd;
        continue;
      }
      out.push("plain", "<");
      i++;
      continue;
    }

    if (line[i] === "&") {
      const semi = line.indexOf(";", i + 1);
      if (
        semi !== -1 &&
        semi - i <= 12 &&
        /^&(?:#\d+|#x[0-9a-fA-F]+|[A-Za-z][A-Za-z0-9]*);$/.test(line.slice(i, semi + 1))
      ) {
        out.push("variable", line.slice(i, semi + 1));
        i = semi + 1;
        continue;
      }
    }

    let nextSpecial = i + 1;
    while (
      nextSpecial < len &&
      line[nextSpecial] !== "<" &&
      line[nextSpecial] !== "&" &&
      !(vueDirectives && line.startsWith("{{", nextSpecial))
    ) {
      nextSpecial++;
    }
    out.push("plain", line.slice(i, nextSpecial));
    i = nextSpecial;
  }
}

function tokenizeVueLine(line: string, state: ScannerState, out: LineEmitter): void {
  const trimmed = line.trim();
  if (state.vueSection === "root") {
    if (/^<script\b/i.test(trimmed) && !/<\/script>\s*$/i.test(trimmed)) {
      tokenizeXmlLine(line, state, out, true);
      state.inXmlTag = false;
      state.vueSection = "script";
      return;
    }
    if (/^<style\b/i.test(trimmed) && !/<\/style>\s*$/i.test(trimmed)) {
      tokenizeXmlLine(line, state, out, true);
      state.inXmlTag = false;
      state.vueSection = "style";
      return;
    }
    if (/^<template\b/i.test(trimmed) && !/<\/template>\s*$/i.test(trimmed)) {
      tokenizeXmlLine(line, state, out, true);
      state.vueSection = "template";
      return;
    }
    tokenizeXmlLine(line, state, out, true);
    return;
  }

  if (state.vueSection === "script") {
    if (/^<\/script>/i.test(trimmed)) {
      state.blockCommentEnd = null;
      state.multilineQuote = null;
      state.vueSection = "root";
      tokenizeXmlLine(line, state, out, true);
      return;
    }
    tokenizeCodeLine(line, CODE_SPECS.typescript!, state, out);
    return;
  }

  if (state.vueSection === "style") {
    if (/^<\/style>/i.test(trimmed)) {
      state.blockCommentEnd = null;
      state.cssDepth = 0;
      state.vueSection = "root";
      tokenizeXmlLine(line, state, out, true);
      return;
    }
    tokenizeCssLine(line, state, out);
    return;
  }

  if (/^<\/template>/i.test(trimmed)) {
    state.vueSection = "root";
  }
  tokenizeXmlLine(line, state, out, true);
}

function tokenizeCssLine(line: string, state: ScannerState, out: LineEmitter): void {
  const len = line.length;
  let i = 0;

  while (i < len) {
    if (state.blockCommentEnd) {
      const endIdx = line.indexOf("*/", i);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        return;
      }
      out.push("comment", line.slice(i, endIdx + 2));
      state.blockCommentEnd = null;
      i = endIdx + 2;
      continue;
    }

    const ch = line[i]!;
    if (isWhitespace(ch)) {
      let end = i + 1;
      while (end < len && isWhitespace(line[end]!)) end++;
      out.push("plain", line.slice(i, end));
      i = end;
      continue;
    }

    if (line.startsWith("/*", i)) {
      const endIdx = line.indexOf("*/", i + 2);
      if (endIdx === -1) {
        out.push("comment", line.slice(i));
        state.blockCommentEnd = "*/";
        return;
      }
      out.push("comment", line.slice(i, endIdx + 2));
      i = endIdx + 2;
      continue;
    }

    if (ch === "{") {
      state.cssDepth++;
      out.push("punctuation", "{");
      i++;
      continue;
    }
    if (ch === "}") {
      state.cssDepth = Math.max(0, state.cssDepth - 1);
      out.push("punctuation", "}");
      i++;
      continue;
    }

    if (ch === '"' || ch === "'") {
      const res = scanQuotedString(line, i, ch, true);
      out.push("string", line.slice(i, res.end));
      i = res.end;
      continue;
    }

    if (ch === "@" && i + 1 < len && isIdentStart(line[i + 1]!)) {
      let end = i + 2;
      while (end < len && (isIdentPart(line[end]!) || line[end] === "-")) end++;
      out.push("decorator", line.slice(i, end));
      i = end;
      continue;
    }

    if (line.startsWith("--", i) && i + 2 < len && isIdentStart(line[i + 2]!)) {
      let end = i + 3;
      while (end < len && (isIdentPart(line[end]!) || line[end] === "-")) end++;
      out.push("variable", line.slice(i, end));
      i = end;
      continue;
    }

    if (state.cssDepth > 0) {
      if (ch === "#" && i + 1 < len && isHexDigit(line[i + 1]!)) {
        let end = i + 1;
        while (end < len && isHexDigit(line[end]!)) end++;
        out.push("number", line.slice(i, end));
        i = end;
        continue;
      }

      if (isDigit(ch) || (ch === "-" && i + 1 < len && isDigit(line[i + 1]!))) {
        let end = ch === "-" ? i + 1 : i;
        while (end < len && (isDigit(line[end]!) || line[end] === ".")) end++;
        while (end < len && (isIdentStart(line[end]!) || line[end] === "%")) end++;
        out.push("number", line.slice(i, end));
        i = end;
        continue;
      }

      if (line.startsWith("!important", i)) {
        out.push("keyword", "!important");
        i += 10;
        continue;
      }

      if (isIdentStart(ch) || ch === "-") {
        let end = i + 1;
        while (end < len && (isIdentPart(line[end]!) || line[end] === "-")) end++;
        let look = end;
        while (look < len && isWhitespace(line[look]!)) look++;
        const isProp =
          look < len && line[look] === ":" && findPrevNonSpaceChar(line, i - 1) !== ":";
        out.push(isProp ? "property" : "plain", line.slice(i, end));
        i = end;
        continue;
      }
    } else {
      if (
        (ch === "." || ch === "#") &&
        i + 1 < len &&
        (isIdentStart(line[i + 1]!) || line[i + 1] === "-")
      ) {
        let end = i + 2;
        while (end < len && (isIdentPart(line[end]!) || line[end] === "-")) end++;
        out.push("attr", line.slice(i, end));
        i = end;
        continue;
      }
      if (ch === ":") {
        let end = i + 1;
        if (line[end] === ":") end++;
        while (end < len && (isIdentPart(line[end]!) || line[end] === "-")) end++;
        out.push("decorator", line.slice(i, end));
        i = end;
        continue;
      }
      if (isIdentStart(ch)) {
        let end = i + 1;
        while (end < len && (isIdentPart(line[end]!) || line[end] === "-")) end++;
        out.push("tag", line.slice(i, end));
        i = end;
        continue;
      }
    }

    if (PUNCTUATION_CHARS.has(ch)) {
      out.push("punctuation", ch);
      i++;
      continue;
    }
    if (SINGLE_OPERATORS.has(ch)) {
      out.push("operator", ch);
      i++;
      continue;
    }

    out.push("plain", ch);
    i++;
  }
}

function tokenizeShellLine(line: string, out: LineEmitter): void {
  const len = line.length;
  let i = 0;

  if (line.startsWith("#!")) {
    out.push("decorator", line);
    return;
  }

  while (i < len) {
    const ch = line[i]!;
    if (isWhitespace(ch)) {
      let end = i + 1;
      while (end < len && isWhitespace(line[end]!)) end++;
      out.push("plain", line.slice(i, end));
      i = end;
      continue;
    }

    if (ch === "#" && (i === 0 || isWhitespace(line[i - 1]!))) {
      out.push("comment", line.slice(i));
      return;
    }

    if (ch === "'" || ch === '"') {
      const res = scanQuotedString(line, i, ch, ch === '"');
      out.push("string", line.slice(i, res.end));
      i = res.end;
      continue;
    }

    if (ch === "$") {
      if (line[i + 1] === "{") {
        const closeBrace = line.indexOf("}", i + 2);
        if (closeBrace !== -1) {
          out.push("variable", line.slice(i, closeBrace + 1));
          i = closeBrace + 1;
          continue;
        }
      }
      if (i + 1 < len && (isIdentPart(line[i + 1]!) || "?@#*$!-".includes(line[i + 1]!))) {
        let end = i + 2;
        if (isIdentStart(line[i + 1]!)) {
          while (end < len && isIdentPart(line[end]!)) end++;
        }
        out.push("variable", line.slice(i, end));
        i = end;
        continue;
      }
    }

    if (
      ch === "-" &&
      (i === 0 || isWhitespace(line[i - 1]!)) &&
      i + 1 < len &&
      !isWhitespace(line[i + 1]!)
    ) {
      let end = i + 1;
      while (end < len && !isWhitespace(line[end]!) && line[end] !== "=" && line[end] !== ";")
        end++;
      out.push("attr", line.slice(i, end));
      i = end;
      continue;
    }

    if (isDigit(ch) && (i === 0 || !isIdentPart(line[i - 1]!))) {
      let end = i + 1;
      while (end < len && (isDigit(line[end]!) || line[end] === ".")) end++;
      out.push("number", line.slice(i, end));
      i = end;
      continue;
    }

    if (isIdentStart(ch)) {
      let end = i + 1;
      while (end < len && (isIdentPart(line[end]!) || line[end] === "-")) end++;
      const word = line.slice(i, end);
      if (line[end] === "=" && !word.includes("-")) {
        out.push("variable", word);
        out.push("operator", "=");
        i = end + 1;
        continue;
      }
      out.push(SHELL_KEYWORDS.has(word) ? "keyword" : "plain", word);
      i = end;
      continue;
    }

    if (
      line.startsWith("&&", i) ||
      line.startsWith("||", i) ||
      line.startsWith(">>", i) ||
      line.startsWith("<<", i)
    ) {
      out.push("operator", line.slice(i, i + 2));
      i += 2;
      continue;
    }

    if (SINGLE_OPERATORS.has(ch)) {
      out.push("operator", ch);
      i++;
      continue;
    }

    if (PUNCTUATION_CHARS.has(ch)) {
      out.push("punctuation", ch);
      i++;
      continue;
    }

    out.push("plain", ch);
    i++;
  }
}

function tokenizeDockerfileLine(line: string, out: LineEmitter): void {
  const trimmed = line.trimStart();
  const leadingLen = line.length - trimmed.length;
  if (leadingLen > 0) out.push("plain", line.slice(0, leadingLen));
  if (!trimmed) return;
  if (trimmed.startsWith("#")) {
    out.push("comment", trimmed);
    return;
  }

  let firstSpace = 0;
  while (firstSpace < trimmed.length && !isWhitespace(trimmed[firstSpace]!)) firstSpace++;
  const firstWord = trimmed.slice(0, firstSpace);
  if (DOCKERFILE_INSTRUCTIONS.has(firstWord.toUpperCase())) {
    out.push("keyword", firstWord);
    tokenizeShellLine(trimmed.slice(firstSpace), out);
    return;
  }
  tokenizeShellLine(trimmed, out);
}

function tokenizeYamlLine(line: string, out: LineEmitter): void {
  const len = line.length;
  let i = 0;

  if (line.trim() === "---" || line.trim() === "...") {
    out.push("punctuation", line);
    return;
  }

  while (i < len && isWhitespace(line[i]!)) i++;
  if (i > 0) out.push("plain", line.slice(0, i));
  if (i >= len) return;

  if (line[i] === "#") {
    out.push("comment", line.slice(i));
    return;
  }

  if (line[i] === "-" && (i + 1 === len || isWhitespace(line[i + 1]!))) {
    out.push("punctuation", "-");
    i++;
    const wsStart = i;
    while (i < len && isWhitespace(line[i]!)) i++;
    if (i > wsStart) out.push("plain", line.slice(wsStart, i));
  }

  // Check for YAML key before `:`
  if (i < len && line[i] !== '"' && line[i] !== "'") {
    const colonIdx = findYamlColon(line, i);
    if (colonIdx !== -1) {
      out.push("property", line.slice(i, colonIdx));
      out.push("punctuation", ":");
      i = colonIdx + 1;
    }
  } else if (i < len && (line[i] === '"' || line[i] === "'")) {
    const res = scanQuotedString(line, i, line[i]!, line[i] === '"');
    let look = res.end;
    while (look < len && isWhitespace(line[look]!)) look++;
    if (look < len && line[look] === ":") {
      out.push("property", line.slice(i, res.end));
      if (look > res.end) out.push("plain", line.slice(res.end, look));
      out.push("punctuation", ":");
      i = look + 1;
    }
  }

  while (i < len) {
    const ch = line[i]!;
    if (isWhitespace(ch)) {
      let end = i + 1;
      while (end < len && isWhitespace(line[end]!)) end++;
      out.push("plain", line.slice(i, end));
      i = end;
      continue;
    }
    if (ch === "#" && isWhitespace(line[i - 1] ?? " ")) {
      out.push("comment", line.slice(i));
      return;
    }
    if (ch === '"' || ch === "'") {
      const res = scanQuotedString(line, i, ch, ch === '"');
      out.push("string", line.slice(i, res.end));
      i = res.end;
      continue;
    }
    if ((ch === "&" || ch === "*") && i + 1 < len && !isWhitespace(line[i + 1]!)) {
      let end = i + 2;
      while (end < len && !isWhitespace(line[end]!) && line[end] !== "," && line[end] !== "]")
        end++;
      out.push("variable", line.slice(i, end));
      i = end;
      continue;
    }
    if (PUNCTUATION_CHARS.has(ch)) {
      out.push("punctuation", ch);
      i++;
      continue;
    }
    let end = i;
    while (end < len && !isWhitespace(line[end]!) && !PUNCTUATION_CHARS.has(line[end]!)) end++;
    const token = line.slice(i, end);
    if (YAML_KEYWORDS.has(token)) {
      out.push("keyword", token);
    } else if (/^-?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?$/.test(token)) {
      out.push("number", token);
    } else {
      out.push("string", token);
    }
    i = end;
  }
}

function findYamlColon(line: string, start: number): number {
  for (let i = start; i < line.length; i++) {
    const ch = line[i]!;
    if (ch === "#" && isWhitespace(line[i - 1] ?? " ")) return -1;
    if (ch === ":" && (i + 1 === line.length || isWhitespace(line[i + 1]!))) {
      return i;
    }
  }
  return -1;
}

function tokenizeIniOrTomlLine(
  line: string,
  isToml: boolean,
  state: ScannerState,
  out: LineEmitter,
): void {
  const len = line.length;
  let i = 0;

  if (isToml && state.multilineQuote) {
    const quote = state.multilineQuote;
    const endIdx = line.indexOf(quote, i);
    if (endIdx === -1) {
      out.push("string", line);
      return;
    }
    out.push("string", line.slice(0, endIdx + quote.length));
    state.multilineQuote = null;
    i = endIdx + quote.length;
  }

  while (i < len && isWhitespace(line[i]!)) i++;
  if (i > 0) out.push("plain", line.slice(0, i));
  if (i >= len) return;

  if (line[i] === "#" || (!isToml && line[i] === ";")) {
    out.push("comment", line.slice(i));
    return;
  }

  // Section header [section] or [[table]]
  if (line[i] === "[") {
    const doubleBracket = isToml && line[i + 1] === "[";
    const closeToken = doubleBracket ? "]]" : "]";
    const openLen = doubleBracket ? 2 : 1;
    const closeIdx = line.indexOf(closeToken, i + openLen);
    if (closeIdx !== -1) {
      out.push("punctuation", line.slice(i, i + openLen));
      out.push("tag", line.slice(i + openLen, closeIdx));
      out.push("punctuation", closeToken);
      i = closeIdx + openLen;
    }
  }

  // Key = Value (or Key: Value in INI)
  const eqIdx = line.indexOf("=", i);
  if (eqIdx > i) {
    const rawKey = line.slice(i, eqIdx);
    const trimmedKeyEnd = rawKey.trimEnd().length;
    out.push("property", rawKey.slice(0, trimmedKeyEnd));
    if (trimmedKeyEnd < rawKey.length) {
      out.push("plain", rawKey.slice(trimmedKeyEnd));
    }
    out.push("operator", "=");
    i = eqIdx + 1;
  }

  while (i < len) {
    const ch = line[i]!;
    if (isWhitespace(ch)) {
      let end = i + 1;
      while (end < len && isWhitespace(line[end]!)) end++;
      out.push("plain", line.slice(i, end));
      i = end;
      continue;
    }
    if ((ch === "#" || (!isToml && ch === ";")) && isWhitespace(line[i - 1] ?? " ")) {
      out.push("comment", line.slice(i));
      return;
    }
    if (isToml && (line.startsWith('"""', i) || line.startsWith("'''", i))) {
      const q = line.slice(i, i + 3);
      const res = scanQuotedString(line, i, q, q === '"""');
      out.push("string", line.slice(i, res.end));
      if (!res.closed) state.multilineQuote = q;
      i = res.end;
      continue;
    }
    if (ch === '"' || ch === "'") {
      const res = scanQuotedString(line, i, ch, ch === '"');
      out.push("string", line.slice(i, res.end));
      i = res.end;
      continue;
    }
    if (PUNCTUATION_CHARS.has(ch)) {
      out.push("punctuation", ch);
      i++;
      continue;
    }
    let end = i;
    while (end < len && !isWhitespace(line[end]!) && !PUNCTUATION_CHARS.has(line[end]!)) end++;
    const word = line.slice(i, end);
    const lower = word.toLowerCase();
    if (
      lower === "true" ||
      lower === "false" ||
      (!isToml && (lower === "yes" || lower === "no" || lower === "on" || lower === "off"))
    ) {
      out.push("keyword", word);
    } else if (/^[+-]?(?:\d[\d_.:T+-]*|0x[0-9a-fA-F_]+)$/.test(word)) {
      out.push("number", word);
    } else {
      out.push("string", word);
    }
    i = end;
  }
}

function tokenizeMarkdownLine(line: string, state: ScannerState, out: LineEmitter): void {
  const trimmed = line.trimStart();
  const indentLen = line.length - trimmed.length;

  const fenceMatch = /^(`{3,}|~{3,})(.*)$/.exec(trimmed);
  if (fenceMatch) {
    const marker = fenceMatch[1]!;
    const info = fenceMatch[2]!;
    if (!state.mdFence) {
      state.mdFence = marker;
      const firstWord = info.trim().split(/\s+/)[0] ?? "";
      state.mdFenceLang = normalizeHighlightLanguage(firstWord);
      if (indentLen > 0) out.push("plain", line.slice(0, indentLen));
      out.push("punctuation", marker);
      if (info) out.push("keyword", info);
      return;
    }
    if (
      marker[0] === state.mdFence[0] &&
      marker.length >= state.mdFence.length &&
      info.trim() === ""
    ) {
      state.mdFence = null;
      state.mdFenceLang = "plaintext";
      if (indentLen > 0) out.push("plain", line.slice(0, indentLen));
      out.push("punctuation", line.slice(indentLen));
      return;
    }
  }

  if (state.mdFence) {
    dispatchSingleLine(line, state.mdFenceLang, createInitialState(), out);
    return;
  }

  const headingMatch = /^(#{1,6})(\s+)(.*)$/.exec(trimmed);
  if (headingMatch) {
    if (indentLen > 0) out.push("plain", line.slice(0, indentLen));
    out.push("keyword", headingMatch[1]!);
    out.push("plain", headingMatch[2]!);
    out.push("tag", headingMatch[3]!);
    return;
  }

  if (/^(?:-\s*){3,}$|^(?:\*\s*){3,}$|^(?:_\s*){3,}$/.test(trimmed)) {
    out.push("punctuation", line);
    return;
  }

  if (trimmed.startsWith(">")) {
    if (indentLen > 0) out.push("plain", line.slice(0, indentLen));
    const alertMatch = /^(>\s*)(\[!(?:NOTE|TIP|IMPORTANT|WARNING|CAUTION)\])(.*)$/i.exec(trimmed);
    if (alertMatch) {
      out.push("punctuation", alertMatch[1]!);
      out.push("decorator", alertMatch[2]!);
      if (alertMatch[3]) out.push("plain", alertMatch[3]);
      return;
    }
    out.push("punctuation", ">");
    out.push("comment", trimmed.slice(1));
    return;
  }

  // Inline highlights inside normal markdown line (code spans, bold, links)
  let i = 0;
  const len = line.length;
  while (i < len) {
    if (line[i] === "`") {
      const endTick = line.indexOf("`", i + 1);
      if (endTick !== -1) {
        out.push("string", line.slice(i, endTick + 1));
        i = endTick + 1;
        continue;
      }
    }
    if (line.startsWith("**", i)) {
      const endBold = line.indexOf("**", i + 2);
      if (endBold !== -1) {
        out.push("keyword", line.slice(i, endBold + 2));
        i = endBold + 2;
        continue;
      }
    }
    if (line[i] === "[") {
      const closeBracket = line.indexOf("](", i + 1);
      if (closeBracket !== -1) {
        const closeParen = line.indexOf(")", closeBracket + 2);
        if (closeParen !== -1) {
          out.push("punctuation", "[");
          out.push("tag", line.slice(i + 1, closeBracket));
          out.push("punctuation", "](");
          out.push("string", line.slice(closeBracket + 2, closeParen));
          out.push("punctuation", ")");
          i = closeParen + 1;
          continue;
        }
      }
    }
    out.push("plain", line[i]!);
    i++;
  }
}

function dispatchSingleLine(
  line: string,
  language: HighlightLanguage,
  state: ScannerState,
  out: LineEmitter,
): void {
  if (line.length === 0) return;

  switch (language) {
    case "plaintext":
      out.push("plain", line);
      return;
    case "json":
      tokenizeJsonLine(line, false, state, out);
      return;
    case "jsonc":
      tokenizeJsonLine(line, true, state, out);
      return;
    case "xml":
    case "html":
      tokenizeXmlLine(line, state, out, false);
      return;
    case "vue":
      tokenizeVueLine(line, state, out);
      return;
    case "css":
      tokenizeCssLine(line, state, out);
      return;
    case "shell":
      tokenizeShellLine(line, out);
      return;
    case "dockerfile":
      tokenizeDockerfileLine(line, out);
      return;
    case "yaml":
      tokenizeYamlLine(line, out);
      return;
    case "toml":
      tokenizeIniOrTomlLine(line, true, state, out);
      return;
    case "ini":
      tokenizeIniOrTomlLine(line, false, state, out);
      return;
    case "markdown":
      tokenizeMarkdownLine(line, state, out);
      return;
    case "csharp":
    case "python":
    case "typescript":
    case "javascript":
    case "rust":
    case "go":
    case "java":
    case "cpp":
    case "sql":
      tokenizeCodeLine(line, CODE_SPECS[language]!, state, out);
      return;
  }
}

export function highlightCode(
  code: string,
  language: HighlightLanguage,
  options: HighlightOptions = {},
): HighlightedLine[] {
  const maxLineLength = Math.max(64, options.maxLineLength ?? DEFAULT_MAX_HIGHLIGHT_LINE_LENGTH);
  const normalized = code.replace(/\r\n?/g, "\n");
  const rawLines = normalized.split("\n");
  const state = createInitialState();
  const result: HighlightedLine[] = new Array(rawLines.length);

  for (let idx = 0; idx < rawLines.length; idx++) {
    const rawLine = rawLines[idx]!;
    const emitter = new LineEmitter();
    if (rawLine.length > maxLineLength) {
      const cap = safeCapIndex(rawLine, maxLineLength);
      dispatchSingleLine(rawLine.slice(0, cap), language, state, emitter);
      // Reset single-line unterminated quote if line was truncated mid-token so next line stays clean
      emitter.push("plain", rawLine.slice(cap));
    } else {
      dispatchSingleLine(rawLine, language, state, emitter);
    }
    result[idx] = {
      lineNumber: idx + 1,
      tokens: emitter.tokens,
    };
  }

  return result;
}
