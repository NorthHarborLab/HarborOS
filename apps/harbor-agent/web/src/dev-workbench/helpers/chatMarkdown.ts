import MarkdownIt, { type Token } from "markdown-it";
import { h, type VNodeChild } from "vue";
import AgentCode from "../components/AgentCode.vue";

const parser = new MarkdownIt({ html: false, linkify: true, breaks: true, maxNesting: 32 });
const allowed = new Set([
  "p",
  "h1",
  "h2",
  "h3",
  "h4",
  "h5",
  "h6",
  "ol",
  "ul",
  "li",
  "em",
  "strong",
  "s",
  "blockquote",
  "table",
  "thead",
  "tbody",
  "tr",
  "th",
  "td",
]);
type Frame = { token: Token; children: VNodeChild[] };
function wrap({ token, children }: Frame): VNodeChild {
  const tag = token.tag;
  if (tag === "a") {
    const url = String(token.attrGet("href") ?? "");
    if (/^https?:\/\//iu.test(url))
      return h(
        "a",
        {
          href: url,
          target: "_blank",
          rel: "noopener noreferrer",
          referrerpolicy: "no-referrer",
        },
        children,
      );
    return h("span", { class: "dw-local-ref" }, children);
  }
  if (!allowed.has(tag) || token.hidden) return children;
  if (tag === "table")
    return h("div", { class: "dw-md-scroll", tabindex: 0 }, [h("table", children)]);
  if (tag === "ol") return h(tag, { start: token.attrGet("start") ?? undefined }, children);
  if (tag === "td" || tag === "th") {
    const align = /^text-align:(left|right|center)$/u.exec(
      String(token.attrGet("style") ?? ""),
    )?.[1];
    return h(tag, { style: { textAlign: align } }, children);
  }
  return h(tag, children);
}

// 只将已知语法映射到 Vue 节点，不使用原始 HTML，也不自动请求模型输出的图片。
function renderTokens(tokens: Token[], copy: (code: string) => void): VNodeChild[] {
  const root: VNodeChild[] = [];
  const stack: Frame[] = [];
  for (const token of tokens) {
    if (token.nesting === 1) {
      stack.push({ token, children: [] });
      continue;
    }
    if (token.nesting === -1) {
      const frame = stack.pop();
      if (frame) (stack.at(-1)?.children ?? root).push(wrap(frame));
      continue;
    }
    const children = stack.at(-1)?.children ?? root;
    switch (token.type) {
      case "inline": {
        const segments = token.children ?? [];
        const first = segments[0];
        const task =
          first?.type === "text" &&
          stack.at(-2)?.token.tag === "li" &&
          stack.at(-2)?.children.length === 0
            ? /^\[([ xX])\]\s+/u.exec(first.content)
            : null;
        if (task && first) {
          children.push(
            h("input", {
              type: "checkbox",
              disabled: true,
              checked: task[1] !== " ",
              "aria-label": task[1] === " " ? "待完成" : "已完成",
            }),
          );
          first.content = first.content.slice(task[0].length);
        }
        children.push(...renderTokens(segments, copy));
        break;
      }
      case "code_inline":
        children.push(h("code", { class: "dw-inline-code" }, token.content));
        break;
      case "fence":
      case "code_block":
        children.push(
          h(AgentCode, {
            onCopyCode: copy,
            language: token.info.trim().split(/\s+/u)[0] || "text",
            code: token.content.replace(/\n$/u, ""),
          }),
        );
        break;
      case "hardbreak":
      case "softbreak":
        children.push(h("br"));
        break;
      case "hr":
        children.push(h("hr"));
        break;
      case "image":
        children.push(h("span", { class: "dw-local-ref" }, token.content || "图片"));
        break;
      default:
        children.push(token.content);
    }
  }
  return root;
}
export function chatMarkdown(content: string, copy: (code: string) => void) {
  return renderTokens(parser.parse(content, {}), copy);
}
