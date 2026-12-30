<script setup lang="ts">
import { appApi } from './api/app'
import { i18nApi } from './api/localization'
import { packUpdateApi } from './api/packs'
import { onMounted, ref } from 'vue'
import { useAppStore } from './stores/appStore'
import { t } from './i18n'
import ShaderWorkbenchView from './views/ShaderWorkbenchView.vue'
import TitleBar from './components/TitleBar.vue'
import ModpackModal from './components/ModpackModal.vue'
import AccountModal from './components/AccountModal.vue'
import CrashAnalyzerModal from './components/CrashAnalyzerModal.vue'
import PlayHubView from './views/PlayHubView.vue'
import InstancesView from './views/InstancesView.vue'
import DiscoverView from './views/DiscoverView.vue'
import MultiplayerView from './views/MultiplayerView.vue'
import NewsView from './views/NewsView.vue'
import SettingsView from './views/SettingsView.vue'

const store = useAppStore()
const modpackModalMode = ref<'import' | 'export' | null>(null)
const showAccounts = ref(false)
const quickUrl = ref('')
const bookmarks = [
  { name: 'Modrinth', url: 'https://modrinth.com/mods' },
  { name: 'CurseForge', url: 'https://www.curseforge.com/minecraft' },
  { name: 'MC 百科 (MCMOD)', url: 'https://www.mcmod.cn/' },
  { name: 'LittleSkin', url: 'https://littleskin.cn/skinlib' },
  { name: 'Minecraft Official', url: 'https://www.minecraft.net/' },
  { name: 'GitHub EraLauncher', url: 'https://github.com/ARE-AAC/EraLauncher' }
]
function openWebUrl(raw?: string) {
  let u = (raw ?? quickUrl.value).trim()
  if (!u) return
  if (!u.startsWith('https://')) u = 'https://' + u.replace(/^http:\/\//i, '')
  appApi.browser({ action: 'open', url: u }).catch(() => {})
}

onMounted(() => {
  store.init()
})
</script>

<template>
  <div class="h-screen w-screen flex flex-col overflow-hidden app-ambient-shell">
    <TitleBar />

    <main class="flex-1 overflow-hidden relative">
      <KeepAlive :include="['DiscoverView', 'NewsView']">
        <PlayHubView
          v-if="store.nav === 'play'"
          key="play"
          @open-accounts="showAccounts = true"
          @open-import="modpackModalMode = 'import'"
          @open-export="modpackModalMode = 'export'"
        />

        <DiscoverView
          v-else-if="store.nav === 'download'"
          key="download"
          @open-import="modpackModalMode = 'import'"
        />

        <ShaderWorkbenchView v-else-if="store.nav === 'shaders'" key="shaders" />
        <MultiplayerView v-else-if="store.nav === 'multiplayer'" key="multiplayer" />

        <InstancesView
          v-else-if="store.nav === 'instances'"
          key="instances"
          @open-import="modpackModalMode = 'import'"
          @open-export="modpackModalMode = 'export'"
        />

        <NewsView v-else-if="store.nav === 'news'" key="news" />

        <div v-else-if="store.nav === 'browser'" key="browser" class="h-full overflow-y-auto px-6 py-8">
          <div class="max-w-3xl mx-auto surface-card p-6 space-y-5">
            <div>
              <h2 class="text-base font-bold">{{ t('browser.title') }}</h2>
              <p class="text-xs mt-1" style="color: var(--text-muted);">{{ t('browser.desc') }}</p>
            </div>
            <div class="flex gap-2">
              <input v-model="quickUrl" @keyup.enter="openWebUrl()" :placeholder="t('browser.urlPlaceholder')" class="field-control flex-1 px-3.5 text-xs font-mono" />
              <button @click="openWebUrl()" class="btn-primary px-5 text-xs">{{ t('browser.open') }}</button>
            </div>
            <div class="grid grid-cols-3 gap-2.5">
              <button
                v-for="b in bookmarks"
                :key="b.url"
                @click="openWebUrl(b.url)"
                class="p-3 rounded-2xl border text-left transition hover:-translate-y-0.5 hover:border-[var(--accent)]"
                style="background: var(--bg-subtle); border-color: var(--border-subtle);"
              >
                <div class="text-xs font-semibold">{{ b.name }}</div>
                <div class="text-[10.5px] font-mono truncate mt-0.5" style="color: var(--text-muted);">{{ b.url }}</div>
              </button>
            </div>
          </div>
        </div>

        <SettingsView v-else key="settings" />
      </KeepAlive>

      <!-- Global Task Progress Floating Capsule -->
      <div
        v-if="store.taskProgress"
        class="fixed bottom-5 right-6 z-40 popover-panel px-4 py-3 w-80"
      >
        <div class="flex justify-between text-xs font-semibold">
          <span class="truncate">{{ store.taskProgress.stage }}</span>
          <span class="font-mono ml-2" style="color: var(--accent);">{{ Math.round(store.taskProgress.percent) }}%</span>
        </div>
        <div class="h-2 rounded-full mt-2 overflow-hidden" style="background: var(--bg-subtle);">
          <div
            class="h-full rounded-full transition-all duration-300"
            :style="{ width: `${store.taskProgress.percent}%`, background: 'linear-gradient(90deg, var(--accent), var(--accent-2))' }"
          />
        </div>
        <div v-if="store.taskProgress.detail" class="text-[11px] mt-1.5 truncate" style="color: var(--text-muted);">{{ store.taskProgress.detail }}</div>
      </div>

      <Teleport to="body">
        <div v-if="store.localizationProgress" role="status" class="popover-panel fixed right-6 bottom-6 z-[120] p-4 w-[360px] text-xs" style="color:var(--text-primary)">
          <div class="flex items-center gap-3">
            <b class="flex-1">{{ store.localizationProgress.stage }}</b>
            <span class="font-mono" style="color:var(--accent)">{{ store.localizationProgress.percent }}%</span>
            <button class="btn-secondary px-3 py-1" @click="i18nApi.cancel()">{{ t('common.cancel') }}</button>
          </div>
          <div class="h-1.5 rounded-full my-2 overflow-hidden" style="background:var(--bg-subtle)">
            <div class="h-full rounded-full transition-all" :style="{ width: store.localizationProgress.percent + '%', background:'var(--accent)' }" />
          </div>
          <p style="color:var(--text-secondary)">{{ store.localizationProgress.detail }}</p>
        </div>
      </Teleport>

      <Teleport to="body">
        <div v-if="store.packProgress" role="status" class="popover-panel fixed right-6 bottom-6 z-[140] p-4 w-[400px] text-xs" style="color:var(--text-primary)">
          <div class="flex items-center gap-3">
            <b class="flex-1 truncate">{{ store.packProgress.stage }}</b>
            <span class="font-mono" style="color:var(--accent)">{{ Math.round(store.packProgress.percent) }}%</span>
            <button class="btn-secondary px-3 py-1" @click="packUpdateApi.cancel()">{{ t('common.cancel') }}</button>
          </div>
          <div class="h-1.5 rounded-full my-2 overflow-hidden" style="background:var(--bg-subtle)">
            <div class="h-full rounded-full transition-all" :style="{ width: store.packProgress.percent + '%', background:'var(--accent)' }"/>
          </div>
          <p class="truncate font-mono text-[11px]" :title="store.packProgress.detail" style="color:var(--text-muted)">{{ store.packProgress.detail }}</p>
        </div>
      </Teleport>

      <!-- Global Pill Toast -->
      <div
        v-if="store.notice"
        class="fixed top-16 left-1/2 -translate-x-1/2 z-50 px-5 py-2.5 rounded-full text-xs font-semibold border shadow-xl backdrop-blur-xl"
        :style="store.notice.type === 'error'
          ? { background: 'rgba(254, 242, 242, 0.94)', borderColor: '#fca5a5', color: '#991b1b' }
          : store.notice.type === 'success'
            ? { background: 'rgba(236, 253, 245, 0.94)', borderColor: '#6ee7b7', color: '#065f46' }
            : { background: 'var(--bg-surface-solid)', borderColor: 'var(--border-strong)', color: 'var(--text-primary)' }"
      >
        {{ store.notice.text }}
      </div>
    </main>

    <ModpackModal v-if="modpackModalMode" :mode="modpackModalMode" @close="modpackModalMode = null" />
    <AccountModal v-if="showAccounts" @close="showAccounts = false" />
    <CrashAnalyzerModal
      v-if="store.activeCrashReport"
      :report="store.activeCrashReport"
      @close="store.activeCrashReport = null"
    />
  </div>
</template>
