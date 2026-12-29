<script setup lang="ts">
import { errorMessage } from '../../api/bridge'
import { discoverApi } from '../../api/discover'
import { vaultApi } from '../../api/vault'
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
    store.showNotice(errorMessage(e) || '加载官方版本列表失败', 'error')
  } finally {
    loading.value = false
  }
}

async function installVanillaVersion() {
  if (!installVerModal.value) return
  installingVer.value = true
  try {
    const inst = await discoverApi.installVersion({
      mcVersion: installVerModal.value,
      name: installVerName.value.trim() || `Minecraft ${installVerModal.value}`,
      loaderType: installVerLoader.value
    })
    let deployed = 0
    if (preinstallVault.value.length > 0) {
      const report = await vaultApi.installToInstance({ instanceId: inst.id, items: preinstallVault.value })
      deployed = report.installedCount
    }
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(
      deployed > 0 ? `已安装「${inst.name}」并预装 ${deployed} 项资源库文件` : `已安装「${inst.name}」并设为当前实例`,
      'success'
    )
    preinstallVault.value = []
    installVerModal.value = null
  } catch (e) {
    store.showNotice(errorMessage(e) || '安装版本失败', 'error')
  } finally {
    installingVer.value = false
    store.taskProgress = null
  }
}

onMounted(loadVanillaManifest)
</script>

<template>
      <div v-if="loading && !manifest" class="text-center py-20 text-xs" style="color: var(--text-muted);">正在同步 Mojang 官方版本清单...</div>
      <template v-else-if="manifest">
        <div class="surface-card surface-card-lift p-5 flex items-center justify-between gap-4 cursor-pointer" @click="installVerModal = manifest.latestRelease; installVerName = `Minecraft ${manifest.latestRelease}`">
          <div class="flex items-center gap-4">
            <div class="w-12 h-12 rounded-2xl flex items-center justify-center font-extrabold text-sm text-white bg-gradient-to-br from-emerald-400 to-teal-600 shadow-lg">MC</div>
            <div>
              <div class="flex items-center gap-2">
                <span class="font-bold text-base">Minecraft {{ manifest.latestRelease }}</span>
                <span class="tag-badge" style="color: var(--accent); background: var(--bg-active);">最新正式版</span>
              </div>
              <div class="text-xs mt-0.5" style="color: var(--text-muted);">点击下载安装（支持一键同步安装 NeoForge / Fabric / Forge）</div>
            </div>
          </div>
          <span class="btn-primary px-5 py-2 text-xs">下载安装</span>
        </div>

        <div
          v-for="grp in [
            { key: 'releases', title: '全部正式版', list: manifest.releases },
            { key: 'snapshots', title: '预览版 (Snapshot)', list: manifest.snapshots },
            { key: 'olds', title: '远古版 (Beta / Alpha)', list: manifest.oldVersions },
            { key: 'april', title: '愚人节版', list: manifest.aprilFools }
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
  <div v-if="installVerModal" class="fixed inset-0 z-50 bg-black/45 backdrop-blur-sm flex items-center justify-center p-6" @click="installVerModal = null; preinstallVault = []">
    <div class="popover-panel w-full max-w-lg max-h-[85vh] overflow-y-auto p-6 space-y-4" @click.stop>
      <div class="flex items-center justify-between">
        <h3 class="font-bold text-base">安装 Minecraft {{ installVerModal }}</h3>
        <button @click="installVerModal = null; preinstallVault = []" class="btn-ghost p-1.5"><X class="w-4 h-4" /></button>
      </div>

      <div class="space-y-1.5">
        <label class="text-xs" style="color: var(--text-muted);">实例名称</label>
        <input v-model="installVerName" class="field-control w-full px-3.5 text-xs" />
      </div>

      <div class="space-y-1.5">
        <label class="text-xs" style="color: var(--text-muted);">同时安装 Mod 加载器</label>
        <div class="grid grid-cols-2 gap-2">
          <button
            v-for="ld in (['Vanilla', 'NeoForge', 'Fabric', 'Forge'] as const)"
            :key="ld"
            @click="installVerLoader = ld"
            class="py-2.5 rounded-2xl border text-xs font-semibold transition"
            :style="installVerLoader === ld
              ? { borderColor: 'var(--accent)', background: 'var(--bg-active)', color: 'var(--accent)' }
              : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)', color: 'var(--text-primary)' }"
          >{{ ld === 'Vanilla' ? '纯净原版' : ld }}</button>
        </div>
      </div>

      <VaultPickerSection v-model="preinstallVault" compact />

      <button @click="installVanillaVersion" :disabled="installingVer" class="btn-primary w-full py-2.5 text-xs">
        {{ installingVer ? '正在下载并安装...' : '开始下载安装' }}
      </button>
    </div>
  </div>

</template>
