import { bridge } from './bridge'
import { useAppStore } from '../stores/appStore'

export interface ModelStatus {
  modelPath: string
  serverPath: string
  hasModel: boolean
  hasServer: boolean
  ready: boolean
}
export interface ModLanguage {
  fileName: string
  domain: string
  total: number
  missing: number
  warning?: string
}
type Result = {
  counts: { total: number; tier1: number; tier2: number; cached: number; missing: number }
  output?: string
  warnings: string[]
}

export async function translate(instanceId: string, kind: 'mod' | 'all' | 'shader', name?: string) {
  const store = useAppStore()
  const method = { mod: 'translateMod', all: 'translateInstanceMods', shader: 'translateShader' }[kind]
  try {
    const result = await bridge.call<Result>('i18n.' + method, { instanceId, name })
    const { tier1, tier2, cached, missing, total } = result.counts
    const summary = total ? `词库 ${tier1} · 模型 ${tier2} · 缓存 ${cached} · 保留原文 ${missing}` : '没有待补全的词条'
    store.showNotice(result.warnings[0] || summary, result.warnings.length || missing ? 'info' : 'success')
    if (kind !== 'shader') await store.reloadInstances()
    return summary + (result.warnings.length ? ' · ' + result.warnings.join('；') : '')
  } catch (e: any) {
    store.showNotice(e.message, 'error')
    return ''
  }
}
