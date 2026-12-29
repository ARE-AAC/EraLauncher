import { ref } from 'vue'
import zhCN from './locales/zh-CN.json'
import zhTW from './locales/zh-TW.json'
import enUS from './locales/en-US.json'

export type LocaleId = 'zh-CN' | 'zh-TW' | 'en-US'
export type MessageKey = keyof typeof zhCN

export interface LocaleOption {
  id: LocaleId
  label: string
  nativeLabel: string
  shortLabel: string
}

export const LOCALE_OPTIONS: readonly LocaleOption[] = [
  { id: 'zh-CN', label: 'Simplified Chinese', nativeLabel: '简体中文', shortLabel: '简' },
  { id: 'zh-TW', label: 'Traditional Chinese', nativeLabel: '繁體中文', shortLabel: '繁' },
  { id: 'en-US', label: 'English', nativeLabel: 'English', shortLabel: 'EN' }
] as const

const DICTIONARIES: Record<LocaleId, Record<MessageKey, string>> = {
  'zh-CN': zhCN,
  'zh-TW': zhTW,
  'en-US': enUS
}

export const currentLocale = ref<LocaleId>('zh-CN')

export function normalizeLocale(raw?: string | null): LocaleId {
  if (!raw) return 'zh-CN'
  const lower = raw.trim().toLowerCase()
  if (lower.startsWith('en')) return 'en-US'
  if (lower === 'zh-tw' || lower === 'zh-hk' || lower === 'zh-hant') return 'zh-TW'
  return 'zh-CN'
}

export function applyLocale(raw?: string | null): LocaleId {
  const next = normalizeLocale(raw)
  currentLocale.value = next
  if (typeof document !== 'undefined') {
    document.documentElement.lang = next
    document.title = next === 'en-US'
      ? 'StarEra Launcher · 浮星启动器'
      : next === 'zh-TW'
        ? '浮星啟動器 · StarEra Launcher'
        : '浮星启动器 · StarEra Launcher'
  }
  return next
}

export function t(key: MessageKey, params?: Record<string, string | number>): string {
  const dict = DICTIONARIES[currentLocale.value] ?? zhCN
  let text = dict[key] ?? zhCN[key] ?? key
  if (params) {
    for (const [k, v] of Object.entries(params)) {
      text = text.replaceAll(`{${k}}`, String(v))
    }
  }
  return text
}

export function useI18n() {
  return {
    locale: currentLocale,
    locales: LOCALE_OPTIONS,
    t,
    applyLocale,
    normalizeLocale
  }
}
