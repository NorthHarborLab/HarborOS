import MarkdownIt from "markdown-it";

const renderer = new MarkdownIt({ html: false, linkify: false, typographer: false });
// 预览不执行原生 HTML，不主动访问文档提供的网络地址或本地路径。
renderer.renderer.rules.image = (tokens, index) =>
  '<span class="he-image">' +
  renderer.utils.escapeHtml(tokens[index]?.content || "图片") +
  "</span>";
renderer.renderer.rules.link_open = () => '<span class="he-link">';
renderer.renderer.rules.link_close = () => "</span>";
export function renderMarkdown(source: string) {
  return renderer.render(source);
}
