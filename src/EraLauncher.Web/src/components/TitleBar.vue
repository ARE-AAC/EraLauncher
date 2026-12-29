<script setup lang="ts">
import { appApi } from '../api/app'
import { computed, ref, watch, onMounted, onBeforeUnmount } from 'vue'
import { Play, SlidersHorizontal, Compass, Globe, Globe2, Languages, Layers, Newspaper, Settings, Minus, Square, X, Palette, Check, ArrowUpCircle } from 'lucide-vue-next'
import { useAppStore, THEME_PRESETS, type MainTab } from '../stores/appStore'
import { bridge } from '../api/bridge'
import { useI18n, type LocaleId, type MessageKey } from '../i18n'

const store = useAppStore()
const { locale, locales, t } = useI18n()
const showThemes = ref(false)
const showLangs = ref(false)
const themeMenuRef = ref<HTMLElement | null>(null)
const langMenuRef = ref<HTMLElement | null>(null)

watch([showThemes, showLangs], ([tOpen, lOpen]) => {
  if (!bridge.isHostAvailable || store.nav !== 'browser' || !store.browserState.open) return
  appApi.browser({ action: tOpen || lOpen ? 'hide' : 'show' }).catch(() => {})
})

const mainTabs = computed<{ id: MainTab; label: string; icon: import("vue").Component }[]>(() => [
  { id: 'play', label: t('nav.play'), icon: Play },
  { id: 'download', label: t('nav.download'), icon: Compass },
  { id: 'shaders', label: t('nav.shaders'), icon: SlidersHorizontal },
  { id: 'multiplayer', label: t('nav.multiplayer'), icon: Globe },
  { id: 'instances', label: t('nav.instances'), icon: Layers },
  { id: 'news', label: t('nav.news'), icon: Newspaper },
  { id: 'browser', label: t('nav.browser'), icon: Globe2 },
  { id: 'settings', label: t('nav.settings'), icon: Settings }
])

const activeLocaleShort = computed(() => locales.find((l) => l.id === locale.value)?.shortLabel ?? '简')

async function switchLocale(next: LocaleId) {
  store.config.uiLanguage = next
  showLangs.value = false
  await store.saveConfig()
}

function themeName(id: string): string {
  return t(`theme.${id}.name` as MessageKey)
}

function themeDesc(id: string): string {
  return t(`theme.${id}.desc` as MessageKey)
}

function winAction(action: string) {
  if (bridge.isHostAvailable) appApi.window({ action }).catch(() => {})
}

function startDrag(e: MouseEvent) {
  if ((e.target as HTMLElement).closest('button, select, input, .no-drag')) return
  winAction('drag')
}

function onDocClick(e: MouseEvent) {
  const target = e.target as Node
  if (showThemes.value && themeMenuRef.value && !themeMenuRef.value.contains(target)) showThemes.value = false
  if (showLangs.value && langMenuRef.value && !langMenuRef.value.contains(target)) showLangs.value = false
}

onMounted(() => document.addEventListener('mousedown', onDocClick))
onBeforeUnmount(() => document.removeEventListener('mousedown', onDocClick))
</script>

<template>
  <header
    class="h-[60px] flex items-center justify-between px-5 shrink-0 z-30 select-none"
    @mousedown="startDrag"
    @dblclick="winAction('maximize')"
  >
    <!-- Brand Mark with Custom Original Starlight Cat Squircle Icon -->
    <button
      @click="store.nav = 'play'"
      class="flex items-center gap-2.5 min-w-[184px] text-left group no-drag"
    >
      <img
        src="/brand/era-icon.png"
        :alt="t('brand.name')"
        class="w-9 h-9 rounded-[11px] shadow-md transition-transform duration-300 group-hover:scale-105 group-hover:-rotate-3 shrink-0"
      />
      <div>
        <div class="font-bold text-[14px] tracking-tight leading-tight flex items-center gap-1.5">
          <span>{{ t('brand.name') }}</span>
        </div>
        <div class="text-[10.5px] leading-tight mt-0.5" style="color: var(--text-muted);">{{ t('brand.subtitle') }}</div>
      </div>
    </button>

    <!-- Floating Frosted Glass Capsule Navigation (Single-Layer, Zero Hidden Drawers) -->
    <nav
      class="flex items-center gap-1 p-1 rounded-full border no-drag backdrop-blur-xl shadow-sm"
      style="background: var(--bg-surface); border-color: var(--border-subtle);"
    >
      <button
        v-for="tab in mainTabs"
        :key="tab.id"
        @click="store.nav = tab.id"
        class="h-8 px-3 xl:px-4 whitespace-nowrap rounded-full text-xs font-medium flex items-center gap-1.5 transition-all duration-200 hover:bg-[var(--bg-hover)]"
        :style="store.nav === tab.id
          ? { background: 'linear-gradient(135deg, var(--accent), var(--accent-2))', color: 'var(--accent-fg)', fontWeight: 600, boxShadow: '0 6px 16px -6px var(--accent)' }
          : { color: 'var(--text-secondary)' }"
      >
        <component :is="tab.icon" class="w-3.5 h-3.5" />
        <span>{{ tab.label }}</span>
        <span
          v-if="tab.id === 'browser' && store.browserState.open"
          class="w-1.5 h-1.5 rounded-full bg-emerald-400 shrink-0"
        />
      </button>
    </nav>

    <!-- Right Update Pill + Language Switcher + Theme Switcher + Soft Circular Window Controls -->
    <div class="flex items-center gap-1.5 min-w-[184px] justify-end no-drag">
      <button
        v-if="store.updateInfo?.hasUpdate"
        @click="store.nav = 'settings'"
        class="h-8 px-3 rounded-full text-[11px] font-semibold flex items-center gap-1.5 transition animate-pulse"
        style="background: var(--bg-active); color: var(--accent); border: 1px solid var(--border-strong);"
        :title="t('topbar.updateAvailable')"
      >
        <ArrowUpCircle class="w-3.5 h-3.5" />
        <span>v{{ store.updateInfo.latestVersion }}</span>
      </button>

      <div ref="langMenuRef" class="relative">
        <button
          @click="showLangs = !showLangs; showThemes = false"
          class="h-8 px-2.5 rounded-full border text-xs font-medium flex items-center gap-1 transition hover:border-[var(--border-strong)]"
          style="background: var(--bg-surface); border-color: var(--border-subtle); color: var(--text-secondary);"
          :title="t('topbar.languageTitle')"
        >
          <Languages class="w-3.5 h-3.5" style="color: var(--accent);" />
          <span class="font-mono text-[11px]">{{ activeLocaleShort }}</span>
        </button>

        <div
          v-if="showLangs"
          class="popover-panel absolute right-0 top-10 w-44 p-2 z-50"
        >
          <div class="px-2.5 py-1 text-[11px] font-semibold" style="color: var(--text-muted);">{{ t('topbar.languageHeading') }}</div>
          <button
            v-for="item in locales"
            :key="item.id"
            @click="switchLocale(item.id)"
            class="w-full flex items-center justify-between gap-2 px-2.5 py-2 rounded-xl text-xs text-left transition hover:bg-[var(--bg-hover)]"
            :style="locale === item.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-primary)' }"
          >
            <span>{{ item.nativeLabel }}</span>
            <Check v-if="locale === item.id" class="w-3.5 h-3.5 shrink-0" />
          </button>
        </div>
      </div>

      <div ref="themeMenuRef" class="relative">
        <button
          @click="showThemes = !showThemes; showLangs = false"
          class="h-8 px-3 rounded-full border text-xs font-medium flex items-center gap-1.5 transition hover:border-[var(--border-strong)]"
          style="background: var(--bg-surface); border-color: var(--border-subtle); color: var(--text-secondary);"
          :title="t('topbar.themeTitle')"
        >
          <Palette class="w-3.5 h-3.5" style="color: var(--accent);" />
          <span>{{ t('topbar.theme') }}</span>
        </button>

        <div
          v-if="showThemes"
          class="popover-panel absolute right-0 top-10 w-56 p-2 z-50"
        >
          <div class="px-2.5 py-1 text-[11px] font-semibold" style="color: var(--text-muted);">{{ t('topbar.themeHeading') }}</div>
          <button
            v-for="p in THEME_PRESETS"
            :key="p.id"
            @click="store.setThemePreset(p.id); showThemes = false"
            class="w-full flex items-center justify-between gap-2 px-2.5 py-2 rounded-xl text-xs text-left transition hover:bg-[var(--bg-hover)]"
            :style="store.config.themePreset === p.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)' }
              : { color: 'var(--text-primary)' }"
          >
            <div class="flex items-center gap-2.5 min-w-0">
              <span
                class="w-5 h-5 rounded-full border shrink-0 flex items-center justify-center shadow-inner"
                :style="{ background: p.bg, borderColor: 'var(--border-strong)' }"
              >
                <span class="w-2.5 h-2.5 rounded-full" :style="{ background: p.color }" />
              </span>
              <div class="min-w-0">
                <div class="font-semibold leading-tight">{{ themeName(p.id) }}</div>
                <div class="text-[10px] leading-tight mt-0.5" style="color: var(--text-muted);">{{ themeDesc(p.id) }}</div>
              </div>
            </div>
            <Check v-if="store.config.themePreset === p.id" class="w-3.5 h-3.5 shrink-0" />
          </button>
        </div>
      </div>

      <button @click="winAction('minimize')" class="btn-ghost w-8 h-8 flex items-center justify-center" :title="t('topbar.minimize')">
        <Minus class="w-3.5 h-3.5" />
      </button>
      <button @click="winAction('maximize')" class="btn-ghost w-8 h-8 flex items-center justify-center" :title="t('topbar.maximize')">
        <Square class="w-3 h-3" />
      </button>
      <button
        @click="winAction('close')"
        class="w-8 h-8 rounded-full flex items-center justify-center transition hover:bg-rose-500 hover:text-white"
        style="color: var(--text-secondary);"
        :title="t('topbar.close')"
      >
        <X class="w-3.5 h-3.5" />
      </button>
    </div>
  </header>
</template>
