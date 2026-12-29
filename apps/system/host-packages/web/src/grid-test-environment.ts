import { builtinEnvironments } from "vitest/runtime";

// Compile the client render functions while using Vue's in-memory renderer in Node.
export default { ...builtinEnvironments.node, name: "grid", viteEnvironment: "client" };
