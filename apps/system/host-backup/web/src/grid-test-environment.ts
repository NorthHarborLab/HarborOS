import { builtinEnvironments } from "vitest/runtime";

// 编译客户端渲染函数，使用 Vue 自定义渲染器在 Node 中验证真实的挂载顺序。
export default { ...builtinEnvironments.node, name: "grid", viteEnvironment: "client" };
