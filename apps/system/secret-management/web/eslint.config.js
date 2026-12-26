import js from "@eslint/js";
import globals from "globals";
import tseslint from "typescript-eslint";
import pluginVue from "eslint-plugin-vue";
import vueParser from "vue-eslint-parser";
export default tseslint.config(
  { ignores: ["dist/**", ".artifacts/**", "vendor/**"] },
  js.configs.recommended,
  ...tseslint.configs.recommended,
  {
    files: ["**/*.{ts,vue}"],
    languageOptions: {
      parser: vueParser,
      parserOptions: { parser: tseslint.parser, sourceType: "module" },
      globals: globals.browser,
    },
    plugins: { vue: pluginVue },
    rules: {
      ...pluginVue.configs["flat/recommended"].rules,
      "vue/multi-word-component-names": "off",
    },
  },
);
