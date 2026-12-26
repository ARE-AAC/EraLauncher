import vue from 'eslint-plugin-vue'
import ts from 'typescript-eslint'

export default [
  ...vue.configs['flat/base'],
  {
    files: ['src/**/*.{ts,vue}'],
    plugins: { '@typescript-eslint': ts.plugin },
    rules: {
      '@typescript-eslint/no-explicit-any': 'error',
      '@typescript-eslint/no-unused-vars': ['error', { argsIgnorePattern: '^_' }]
    }
  },
  { files: ['src/**/*.ts'], languageOptions: { parser: ts.parser } },
  {
    files: ['src/**/*.vue'],
    languageOptions: { parserOptions: { parser: ts.parser } },
    rules: {
      'vue/no-unused-vars': 'error',
      'vue/no-restricted-html-elements': ['error', 'select', 'datalist']
    }
  }
]
