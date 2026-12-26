// 前 11 个编号与现有 Worker 协议兼容，8 是不覆盖基础语法的占位符。
export const categories = [
  "comment",
  "string",
  "number",
  "keyword",
  "type",
  "tag",
  "attribute.name",
  "delimiter",
  "identifier",
  "variable",
  "regexp",
  "comment.doc",
  "keyword.control",
  "class",
  "interface",
  "enum",
  "function",
  "method",
  "property",
  "parameter",
  "constant",
  "decorator",
  "operator",
];

const patterns: [RegExp, string][] = [
  [/^comment\.(?:(?:line|block)\.)?(?:doc|documentation)\b/, "comment.doc"],
  [/^comment\b/, "comment"],
  [/^(?:string\.regexp|regexp)\b/, "regexp"],
  [/^string\b/, "string"],
  [/^(?:constant\.numeric|number)\b/, "number"],
  [/^(?:keyword\.operator|operator)\b/, "operator"],
  [/^keyword\.control\b/, "keyword.control"],
  [/^(?:entity\.name\.tag|tag)\b/, "tag"],
  [
    /^(?:entity\.other\.attribute|support\.type\.property-name|meta\.tag\.key|meta\.property-name|attribute\.name)\b/,
    "attribute.name",
  ],
  [
    /^(?:(?:entity\.name\.(?:type\.|function\.)?|storage\.type\.|meta\.|support\.type\.)?(?:decorator|annotation|attribute))\b/,
    "decorator",
  ],
  [
    /^(?:(?:entity\.name\.(?:type\.)?|support\.(?:type\.)?|storage\.type\.)?interface)\b/,
    "interface",
  ],
  [/^(?:(?:entity\.name\.(?:type\.)?|support\.(?:type\.)?|storage\.type\.)?enum)\b/, "enum"],
  [/^(?:(?:entity\.name\.(?:type\.)?|support\.(?:type\.)?|storage\.type\.)?class)\b/, "class"],
  [/^(?:(?:entity\.name\.|support\.|variable\.)?(?:function\.)?method)\b/, "method"],
  [/^(?:(?:entity\.name\.|support\.|variable\.)?function)\b/, "function"],
  [/^(?:(?:variable\.|entity\.name\.)?parameter)\b/, "parameter"],
  [
    /^(?:constant|variable\.(?:other\.)?(?:constant|readonly|enum-member)|entity\.name\.constant)\b/,
    "constant",
  ],
  [
    /^(?:variable\.(?:other\.)?(?:property|field|member|object\.property)|entity\.name\.(?:property|field)|support\.type\.property|property)\b/,
    "property",
  ],
  [/^(?:variable|entity\.name\.variable)\b/, "variable"],
  [/^(?:type|entity\.name|support|storage\.type)\b/, "type"],
  [/^(?:keyword|storage)\b/, "keyword"],
  [/^(?:punctuation|delimiter)\b/, "delimiter"],
];
const matchers = patterns.map(([pattern, name]) => ({ pattern, id: categories.indexOf(name) }));

export function category(scopes: readonly string[]) {
  for (let i = scopes.length - 1; i >= 0; i--) {
    const name = scopes[i]!;
    for (const { pattern, id } of matchers) if (pattern.test(name)) return id;
  }
  return 8;
}
