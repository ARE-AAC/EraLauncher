import { appApi } from '../api/app'
import { ref, type Ref } from 'vue'
import { bridge } from '../api/bridge'
import type { LauncherConfig, ThemePresetId } from './models'

export const THEME_PRESETS: { id: ThemePresetId; name: string; desc: string; bg: string; color: string; isDark: boolean }[] = [
  { id: 'starlight', name: '星光晨露', desc: '柔雾紫韵 · 浅色通透', bg: '#f3f4fa', color: '#6366f1', isDark: false },
  { id: 'midnight', name: '星夜极光', desc: '深空星云 · 沉浸暗夜', bg: '#0c0f1a', color: '#818cf8', isDark: true },
  { id: 'bohemia', name: '波西米亚琥珀', desc: '暮色烛火 · 典雅暖金', bg: '#13100d', color: '#dba64b', isDark: true },
  { id: 'meadow', name: '林间微风', desc: '青岚晨雾 · 清新护眼', bg: '#f1f7f4', color: '#10b981', isDark: false }
]

export function normalizeThemePreset(raw?: string): ThemePresetId {
  switch (raw) {
    case 'starlight':
    case 'midnight':
    case 'bohemia':
    case 'meadow':
      return raw
    case 'graphite':
    case 'aurora':
      return 'midnight'
    case 'sage':
    case 'forest':
      return 'meadow'
    default:
      return 'starlight'
  }
}

export function useThemeState(config: Ref<LauncherConfig>, saveConfig: () => Promise<void>) {
  const customHeroDataUrl = ref<string | null>(null)
  function applyVisualTheme() {
    const html = document.documentElement
    const preset = normalizeThemePreset(config.value.themePreset)
    html.classList.remove(
      'theme-starlight', 'theme-midnight', 'theme-bohemia', 'theme-meadow',
      'theme-paper', 'theme-graphite', 'theme-sage', 'theme-ocean', 'theme-aurora', 'theme-forest', 'theme-sakura', 'light'
    )
    if (preset !== 'starlight') {
      html.classList.add(`theme-${preset}`)
    }
    html.classList.toggle('reduce-motion', !config.value.enableAnimations)
    const meta = THEME_PRESETS.find((p) => p.id === preset) ?? THEME_PRESETS[0]
    if (bridge.isHostAvailable) {
      appApi.window({ action: meta.isDark ? 'theme-dark' : 'theme-light' }).catch(() => {})
    }
  }

  async function setThemePreset(preset: ThemePresetId) {
    const meta = THEME_PRESETS.find((p) => p.id === preset) ?? THEME_PRESETS[0]
    config.value.themePreset = preset
    config.value.themeMode = meta.isDark ? 'dark' : 'light'
    await saveConfig()
  }

  async function refreshCustomHero() {
    if (!bridge.isHostAvailable) return
    try {
      const res = await appApi.getCustomHeroUrl()
      customHeroDataUrl.value = res.dataUrl
    } catch {
      customHeroDataUrl.value = null
    }
  }

  return { customHeroDataUrl, applyVisualTheme, setThemePreset, refreshCustomHero }
}
