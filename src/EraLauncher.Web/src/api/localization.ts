import { errorMessage, endpoint } from './bridge'
import { useAppStore } from '../stores/appStore'

export const shadersApi = {
  list: endpoint('shaders.list'),
  setActive: endpoint('shaders.setActive'),
  inspect: endpoint('shaders.inspect'),
  syncChinese: endpoint('shaders.syncChinese'),
  restoreOriginal: endpoint('shaders.restoreOriginal'),
  saveConfig: endpoint('shaders.saveConfig'),
  resetConfig: endpoint('shaders.resetConfig'),
}

export const i18nApi = {
  status: endpoint('i18n.status'),
  downloadModel: endpoint('i18n.downloadModel'),
  scanInstanceMods: endpoint('i18n.scanInstanceMods'),
  syncCommunity: endpoint('i18n.syncCommunity'),
  translateInstanceMods: endpoint('i18n.translateInstanceMods'),
  translateShader: endpoint('i18n.translateShader'),
  translateMod: endpoint('i18n.translateMod'),
  cancel: endpoint('i18n.cancel'),
}

export type * from './translationTypes'

export async function translate(
  instanceId: string,
  kind: 'mod' | 'all' | 'shader',
  name?: string,
  targetLang = 'zh_cn',
  includeResourcePacks = true
) {
  const store = useAppStore()
  const method = ({ mod: 'translateMod', all: 'translateInstanceMods', shader: 'translateShader' } as const)[kind]
  try {
    const payload = kind === 'shader'
      ? { instanceId, name, targetLang }
      : { instanceId, name, targetLang, includeResourcePacks }
    const result = await i18nApi[method](payload)
    const { tier1, tier2, cached, missing, total } = result.counts
    const summary = total ? `词库 ${tier1} · 模型 ${tier2} · 缓存 ${cached} · 保留原文 ${missing}` : '没有待补全的词条'
    store.showNotice(result.warnings[0] || summary, result.warnings.length || missing ? 'info' : 'success')
    if (kind !== 'shader') await store.reloadInstances()
    return summary + (result.warnings.length ? ' · ' + result.warnings.join('；') : '')
  } catch (e) {
    store.showNotice(errorMessage(e), 'error')
    return ''
  }
}
