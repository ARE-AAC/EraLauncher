<script setup lang="ts">
import { useSettings } from './useSettings'
import { errorMessage } from '../../api/bridge'
import { appApi, dialogApi } from '../../api/app'
import { Check, ImagePlus, Languages, RotateCcw } from 'lucide-vue-next'
import { THEME_PRESETS } from '../../stores/appStore'
import { useI18n, type LocaleId, type MessageKey } from '../../i18n'

const { store, save } = useSettings()
const { locale, locales, t } = useI18n()

async function selectLanguage(next: LocaleId) {
  store.config.uiLanguage = next
  await save(false)
}

function themeName(id: string): string {
  return t(`theme.${id}.name` as MessageKey)
}

function themeDesc(id: string): string {
  return t(`theme.${id}.desc` as MessageKey)
}

async function pickCustomHero() {
  const res = await dialogApi.pickFile({
    title: t('dialog.image'),
    filter: t('dialog.images') + '|*.png;*.jpg;*.jpeg;*.webp'
  })
  if (!res.path) return
  try {
    const out = await appApi.setCustomHero({ path: res.path })
    store.config.customHeroBackgroundPath = out.savedPath
    store.customHeroDataUrl = out.dataUrl
    store.showNotice('首页自定义背景已更新', 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '设置背景失败', 'error')
  }
}

async function resetHero() {
  await appApi.clearCustomHero().catch(() => {})
  store.config.customHeroBackgroundPath = null
  store.customHeroDataUrl = null
  store.showNotice('已恢复默认暮色山谷原画', 'info')
}
</script>

<template>
  <div class="surface-card p-6 space-y-4">
    <div>
      <div class="font-bold text-base flex items-center gap-2">
        <Languages class="w-4 h-4" style="color: var(--accent);" />
        <span>{{ t('settings.langTitle') }}</span>
      </div>
      <div class="text-xs mt-0.5" style="color: var(--text-muted);">{{ t('settings.langDesc') }}</div>
    </div>

    <div class="grid grid-cols-3 gap-3">
      <button
        v-for="item in locales"
        :key="item.id"
        @click="selectLanguage(item.id)"
        class="p-3.5 rounded-2xl border text-left transition flex items-center justify-between gap-3 hover:-translate-y-0.5"
        :style="locale === item.id
          ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
          : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
      >
        <div>
          <div class="text-xs font-bold">{{ item.nativeLabel }}</div>
          <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">{{ item.label }}</div>
        </div>
        <Check v-if="locale === item.id" class="w-4 h-4 shrink-0" style="color: var(--accent);" />
      </button>
    </div>
  </div>

  <div class="surface-card p-6 space-y-5">
    <div class="flex items-center justify-between gap-4">
      <div>
        <div class="font-bold text-base">{{ t('settings.themeTitle') }}</div>
        <div class="text-xs mt-0.5" style="color: var(--text-muted);">{{ t('settings.themeDesc') }}</div>
      </div>
      <img src="/brand/era-icon.png" alt="" class="w-12 h-12 rounded-2xl shadow-md" />
    </div>

    <div class="grid grid-cols-2 gap-3.5">
      <button
        v-for="p in THEME_PRESETS"
        :key="p.id"
        @click="store.setThemePreset(p.id)"
        class="p-4 rounded-2xl border text-left transition flex items-center justify-between gap-3 hover:-translate-y-0.5"
        :style="store.config.themePreset === p.id
          ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
          : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
      >
        <div class="flex items-center gap-3">
          <span class="w-9 h-9 rounded-full border shrink-0 flex items-center justify-center shadow-inner" :style="{ background: p.bg, borderColor: 'var(--border-strong)' }">
            <span class="w-4 h-4 rounded-full" :style="{ background: p.color }" />
          </span>
          <div>
            <div class="text-xs font-bold">{{ themeName(p.id) }}</div>
            <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">{{ themeDesc(p.id) }}</div>
          </div>
        </div>
        <Check v-if="store.config.themePreset === p.id" class="w-4 h-4 shrink-0" style="color: var(--accent);" />
      </button>
    </div>
  </div>

  <div class="surface-card p-6 space-y-4">
    <div class="font-bold text-sm">{{ t('settings.heroTitle') }}</div>

    <div class="flex items-center justify-between gap-4 p-4 rounded-2xl border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
      <div class="flex items-center gap-3.5 min-w-0">
        <img :src="store.customHeroDataUrl || '/brand/era-hero-bg.jpg'" class="w-24 h-14 rounded-xl object-cover shrink-0 border" style="border-color: var(--border-subtle);" />
        <div class="min-w-0">
          <div class="text-xs font-semibold">{{ t('settings.heroCustomTitle') }}</div>
          <div class="text-[11px] truncate mt-0.5" style="color: var(--text-muted);">
            {{ store.config.customHeroBackgroundPath ? t('settings.heroUsingCustom') : t('settings.heroUsingDefault') }}
          </div>
        </div>
      </div>
      <div class="flex gap-2 shrink-0">
        <button @click="pickCustomHero" class="btn-primary px-3.5 py-1.5 text-xs flex items-center gap-1.5"><ImagePlus class="w-3.5 h-3.5" /> {{ t('settings.heroPick') }}</button>
        <button v-if="store.customHeroDataUrl" @click="resetHero" class="btn-secondary px-3.5 py-1.5 text-xs flex items-center gap-1"><RotateCcw class="w-3.5 h-3.5" /> {{ t('settings.heroReset') }}</button>
      </div>
    </div>

    <div class="space-y-1.5">
      <div class="flex justify-between text-xs">
        <span style="color: var(--text-secondary);">{{ t('settings.heroDim') }}</span>
        <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.heroDimStrength }}%</span>
      </div>
      <input type="range" min="20" max="85" step="5" v-model.number="store.config.heroDimStrength" @change="save(true)" class="w-full accent-[var(--accent)] cursor-pointer" />
    </div>

    <div class="grid grid-cols-2 gap-3 pt-1">
      <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">{{ t('settings.mascotToggle') }}</div>
          <div class="text-[11px]" style="color: var(--text-muted);">{{ t('settings.mascotToggleDesc') }}</div>
        </div>
        <input type="checkbox" v-model="store.config.showMascotGuide" @change="save(true)" class="w-4 h-4 accent-[var(--accent)]" />
      </label>

      <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">{{ t('settings.animToggle') }}</div>
          <div class="text-[11px]" style="color: var(--text-muted);">{{ t('settings.animToggleDesc') }}</div>
        </div>
        <input type="checkbox" v-model="store.config.enableAnimations" @change="save(true)" class="w-4 h-4 accent-[var(--accent)]" />
      </label>
    </div>
  </div>
</template>
