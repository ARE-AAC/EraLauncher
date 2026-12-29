<script setup lang="ts">
import { errorMessage } from '../../api/bridge'
import { discoverApi } from '../../api/discover'
import { finishCreation } from '../../components/vault/finishCreation'
import { t } from '../../i18n'
import { ref, onMounted } from 'vue'
import { Download, ChevronDown, ChevronRight, X } from 'lucide-vue-next'
import { useAppStore } from '../../stores/appStore'
import VaultPickerSection from '../vault/VaultPickerSection.vue'

import type { VaultDeployRef, VersionManifest } from '../../api/contracts'
const store = useAppStore()
const manifest = ref<VersionManifest | null>(null)
const openGroups = ref<Record<string, boolean>>({ releases: true, snapshots: false, olds: false, april: false })
const installVerModal = ref<string | null>(null)
const installVerName = ref('')
const installVerLoader = ref<'Vanilla' | 'NeoForge' | 'Fabric' | 'Forge'>('NeoForge')
const preinstallVault = ref<VaultDeployRef[]>([])
const installingVer = ref(false)
const loading = ref(false)
async function loadVanillaManifest() {
  loading.value = true
  try {
    manifest.value = await discoverApi.versions({ forceRefresh: false })
    if (Array.isArray(manifest.value?.releases)) {
      store.officialReleaseVersions = manifest.value.releases.map((r) => String(r.id))
    }
  } catch (e) {
    store.showNotice(errorMessage(e) || t('audit.manifestFail'), 'error')
  } finally {
    loading.value = false
  }
}

function cancelVersion() {
  installVerModal.value = null
  preinstallVault.value = []
}

async function installVanillaVersion() {
  if (installingVer.value || !installVerModal.value) return
  const previous = store.activeInstance?.id
  const selection = preinstallVault.value.slice()
  installingVer.value = true
  try {
    const inst = await discoverApi.installVersion({
      mcVersion: installVerModal.value,
      name: installVerName.value.trim() || `Minecraft ${installVerModal.value}`,
      loaderType: installVerLoader.value
    })
    cancelVersion()
    await finishCreation(inst, selection, store, previous)
  } catch (e) {
    store.showNotice(errorMessage(e) || t('audit.versionFail'), 'error')
  } finally {
    installingVer.value = false
    store.taskProgress = null
  }
}

onMounted(loadVanillaManifest)
</script>

<template>
      <div v-if="loading && !manifest" class="text-center py-20 text-xs" style="color: var(--text-muted);">{{ t('audit.manifest') }}</div>
      <template v-else-if="manifest">
        <div class="surface-card surface-card-lift p-5 flex items-center justify-between gap-4 cursor-pointer" @click="installVerModal = manifest.latestRelease; installVerName = `Minecraft ${manifest.latestRelease}`">
          <div class="flex items-center gap-4">
            <div class="w-12 h-12 rounded-2xl flex items-center justify-center font-extrabold text-sm text-white bg-gradient-to-br from-emerald-400 to-teal-600 shadow-lg">MC</div>
            <div>
              <div class="flex items-center gap-2">
                <span class="font-bold text-base">Minecraft {{ manifest.latestRelease }}</span>
                <span class="tag-badge" style="color: var(--accent); background: var(--bg-active);">{{ t('audit.latest') }}</span>
              </div>
              <div class="text-xs mt-0.5" style="color: var(--text-muted);">{{ t('audit.versionHint') }}</div>
            </div>
          </div>
          <span class="btn-primary px-5 py-2 text-xs">{{ t('audit.install') }}</span>
        </div>

        <div
          v-for="grp in [
            { key: 'releases', title: t('audit.releases'), list: manifest.releases },
            { key: 'snapshots', title: t('audit.snapshots'), list: manifest.snapshots },
            { key: 'olds', title: t('audit.legacy'), list: manifest.oldVersions },
            { key: 'april', title: t('audit.april'), list: manifest.aprilFools }
          ]"
          :key="grp.key"
          class="surface-card overflow-hidden"
        >
          <button
            @click="openGroups[grp.key] = !openGroups[grp.key]"
            class="w-full px-5 py-3.5 flex items-center justify-between text-xs font-semibold transition"
          >
            <span>{{ grp.title }} <span class="font-normal ml-1" style="color: var(--text-muted);">({{ grp.list?.length || 0 }})</span></span>
            <ChevronDown v-if="openGroups[grp.key]" class="w-4 h-4 opacity-55" />
            <ChevronRight v-else class="w-4 h-4 opacity-55" />
          </button>
          <div v-if="openGroups[grp.key]" class="px-5 pb-5 grid grid-cols-5 gap-2.5 max-h-80 overflow-y-auto border-t pt-4" style="border-color: var(--border-subtle);">
            <button
              v-for="v in (grp.list || []).slice(0, 150)"
              :key="v.id"
              @click="installVerModal = v.id; installVerName = `Minecraft ${v.id}`"
              class="flex items-center justify-between px-3.5 py-2.5 rounded-2xl border text-left transition hover:-translate-y-0.5 hover:border-[var(--accent)]"
              style="background: var(--bg-subtle); border-color: var(--border-subtle);"
            >
              <div class="min-w-0">
                <div class="text-xs font-semibold truncate">{{ v.id }}</div>
                <div class="text-[10px]" style="color: var(--text-muted);">{{ v.releaseTimeUtc?.slice(0, 10) }}</div>
              </div>
              <Download class="w-3.5 h-3.5 opacity-50 shrink-0" />
            </button>
          </div>
        </div>
      </template>
  <!-- Vanilla Version Install Modal -->
  <div v-if="installVerModal" :inert="installingVer" class="fixed inset-0 z-50 bg-black/45 backdrop-blur-sm flex items-center justify-center p-6" @click="!installingVer && cancelVersion()">
    <div class="popover-panel w-full max-w-lg max-h-[85vh] overflow-y-auto p-6 space-y-4" @click.stop>
      <div class="flex items-center justify-between">
        <h3 class="font-bold text-base">{{ t('audit.mc') }} {{ installVerModal }}</h3>
        <button @click="!installingVer && cancelVersion()" class="btn-ghost p-1.5"><X class="w-4 h-4" /></button>
      </div>

      <div class="space-y-1.5">
        <label class="text-xs" style="color: var(--text-muted);">{{ t('audit.instance') }}</label>
        <input v-model="installVerName" class="field-control w-full px-3.5 text-xs" />
      </div>

      <div class="space-y-1.5">
        <label class="text-xs" style="color: var(--text-muted);">{{ t('audit.loader') }}</label>
        <div class="grid grid-cols-2 gap-2">
          <button
            v-for="ld in (['Vanilla', 'NeoForge', 'Fabric', 'Forge'] as const)"
            :key="ld"
            @click="installVerLoader = ld"
            class="py-2.5 rounded-2xl border text-xs font-semibold transition"
            :style="installVerLoader === ld
              ? { borderColor: 'var(--accent)', background: 'var(--bg-active)', color: 'var(--accent)' }
              : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)', color: 'var(--text-primary)' }"
          >{{ ld === 'Vanilla' ? t('audit.vanilla') : ld }}</button>
        </div>
      </div>

      <VaultPickerSection v-model="preinstallVault" compact />

      <button @click="installVanillaVersion" :disabled="installingVer" class="btn-primary w-full py-2.5 text-xs">
        {{ installingVer ? t('audit.progress') : t('audit.start') }}
      </button>
    </div>
  </div>

</template>
