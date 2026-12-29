<script setup lang="ts">
import { errorMessage } from '../../api/bridge'
import { appApi } from '../../api/app'
import { discoverApi } from '../../api/discover'
import { vaultApi } from '../../api/vault'
import { translate } from '../../api/localization'
import { ref } from 'vue'
import { ExternalLink, Download, X, CheckCircle2, Archive } from 'lucide-vue-next'
import { useAppStore } from '../../stores/appStore'
import { t } from '../../i18n'

import type { ResourceItem, ResourceLink, InstallReport } from '../../api/contracts'
const store = useAppStore()
const props = defineProps<{ mcVersion: string }>()
const selectedItem = ref<ResourceItem | null>(null)
const fullLinks = ref<ResourceLink[]>([])
const busyAction = ref(false)
const savingVault = ref(false)
const lastInstallReport = ref<InstallReport | null>(null)
const offer = ref<{ instanceId: string; name: string; kind: 'shader' | 'mod' } | null>(null)

async function acceptTranslation() {
  const item = offer.value
  if (!item || store.activeInstance?.id !== item.instanceId) return
  offer.value = null
  selectedItem.value = null
  const result = await translate(item.instanceId, item.kind, item.name)
  if (result && item.kind === 'shader' && store.activeInstance?.id === item.instanceId && store.nav === 'download') {
    store.shaderTarget = item.name
    store.nav = 'shaders'
  }
}

let revision = 0
async function openDetail(item: ResourceItem) {
  const expected = ++revision
  offer.value = null
  selectedItem.value = item
  lastInstallReport.value = null
  fullLinks.value = item.externalLinks || []
  try {
    const links = await discoverApi.links({
      projectId: item.projectId,
      slug: item.slug,
      title: item.title,
      channel: item.channel
    })
    if (expected === revision && selectedItem.value?.projectId === item.projectId) fullLinks.value = links
  } catch {}
}

async function openUrl(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

async function downloadToActiveInstance(item: ResourceItem) {
  if (busyAction.value) return
  const expected = revision
  const original = store.activeInstance?.id
  const current = () => expected === revision && original === store.activeInstance?.id
  if (item.channel === 'modpack') {
    busyAction.value = true
    try {
      const res = await discoverApi.installModpack({
        projectId: item.projectId,
        mcVersion: props.mcVersion.trim() || undefined,
        customName: item.chineseTitle || item.title
      })
      await store.reloadInstances()
      if (!current()) return
      await store.setActiveInstance(res.instance.id)
      store.showNotice(`整合包「${item.chineseTitle || item.title}」已安装为新实例`, 'success')
      selectedItem.value = null
    } catch (e) {
      if (current()) store.showNotice(errorMessage(e) || '安装整合包失败', 'error')
    } finally {
      busyAction.value = false
      store.taskProgress = null
    }
    return
  }

  if (!store.activeInstance) {
    store.showNotice('请先在首页创建或纳管一个目标实例再下载资源', 'error')
    return
  }

  busyAction.value = true
  lastInstallReport.value = null
  try {
    const instanceId = store.activeInstance.id
    const res = await discoverApi.downloadResource({
      instanceId,
      projectId: item.projectId,
      channel: item.channel
    })
    if (!current()) return
    lastInstallReport.value = res
    if (res.hasChineseLang === false && (item.channel === 'mod' || item.channel === 'shader')) {
      offer.value = { instanceId, name: res.primaryFileName, kind: item.channel }
    }
    await store.reloadInstances()
    if (current()) store.showNotice(res.message || '下载完成', 'success')
  } catch (e) {
    if (current()) store.showNotice(errorMessage(e) || '下载资源失败', 'error')
  } finally {
    busyAction.value = false
    store.taskProgress = null
  }
}

async function saveToVault(item: ResourceItem) {
  if (savingVault.value || busyAction.value) return
  savingVault.value = true
  try {
    const saved = await vaultApi.downloadResource({
      projectId: item.projectId,
      channel: item.channel,
      title: item.chineseTitle || item.title,
      mcVersion: props.mcVersion.trim() || store.activeInstance?.mcVersion || undefined,
      loader: store.activeInstance?.loaderType && store.activeInstance.loaderType !== 'Vanilla'
        ? store.activeInstance.loaderType.toLowerCase()
        : undefined
    })
    store.showNotice(t('vault.savedToVault', { name: saved.displayName || saved.fileName }), 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '存入个人资源库失败', 'error')
  } finally {
    savingVault.value = false
    store.taskProgress = null
  }
}

function close() {
  ++revision
  selectedItem.value = null
  offer.value = null
  fullLinks.value = []
  lastInstallReport.value = null
}
defineExpose({ openDetail, close, downloadToActiveInstance, busyAction })
</script>

<template>
  <!-- Resource Detail Drawer -->
  <Teleport to="body">
    <aside v-if="offer" role="dialog" aria-label="本地离线汉化" class="popover-panel fixed bottom-6 right-6 z-[105] w-96 p-5 text-xs space-y-3" style="color:var(--text-primary)">
      <h3 class="font-bold text-sm">检测到该资源暂缺简体中文，是否立即本地离线汉化？</h3>
      <p class="break-all" style="color:var(--text-muted)">{{ offer.name }}</p>
      <p>{{ offer.kind === 'shader' ? '译文只在光影调参台显示。' : '译文写入独立资源包，原始 Mod 保持不变。' }}</p>
      <div class="flex justify-end gap-2">
        <button class="btn-secondary px-4 py-2" @click="offer = null">暂不</button>
        <button class="btn-primary px-4 py-2" :disabled="!!store.localizationProgress" @click="acceptTranslation">立即汉化</button>
      </div>
    </aside>
  </Teleport>
  <div v-if="selectedItem" class="fixed inset-0 z-50 bg-black/40 backdrop-blur-sm flex justify-end p-3" @click="close">
    <div class="w-[450px] h-full popover-panel p-6 overflow-y-auto space-y-5" @click.stop>
      <div class="flex items-start justify-between gap-3">
        <div class="flex items-center gap-3.5 min-w-0">
          <img v-if="selectedItem.iconUrl" :src="selectedItem.iconUrl" class="w-14 h-14 rounded-2xl object-cover shrink-0 border" style="border-color: var(--border-subtle);" />
          <div class="min-w-0">
            <h3 class="font-bold text-base truncate">{{ selectedItem.chineseTitle || selectedItem.title }}</h3>
            <div class="text-xs truncate mt-0.5" style="color: var(--text-muted);">{{ selectedItem.title }} · 作者 {{ selectedItem.author }}</div>
          </div>
        </div>
        <button @click="close" class="btn-ghost p-1.5"><X class="w-4 h-4" /></button>
      </div>

      <p class="text-xs leading-relaxed" style="color: var(--text-secondary);">{{ selectedItem.description }}</p>

      <div class="space-y-2">
        <div class="text-[11px] font-semibold" style="color: var(--text-muted);">全站外链直达（MC百科 / 官网 / 源码 / Wiki）</div>
        <div class="flex flex-wrap gap-2">
          <button
            v-for="link in fullLinks"
            :key="link.url"
            @click="openUrl(link.url)"
            class="btn-secondary px-3 py-1.5 text-xs inline-flex items-center gap-1"
          >
            <span>{{ link.label }}</span>
            <ExternalLink class="w-3 h-3 opacity-60" />
          </button>
        </div>
      </div>

      <div v-if="lastInstallReport" class="p-4 rounded-2xl border text-xs space-y-1.5" style="background: rgba(16,185,129,0.08); border-color: rgba(16,185,129,0.3);">
        <div class="font-semibold text-emerald-600 flex items-center gap-1.5">
          <CheckCircle2 class="w-4 h-4" /> {{ lastInstallReport.message }}
        </div>
        <div v-if="lastInstallReport.installedDependencies?.length" style="color: var(--text-secondary);">
          自动补齐前置：{{ lastInstallReport.installedDependencies.join('、') }}
        </div>
        <div v-if="lastInstallReport.skippedExistingDependencies?.length" style="color: var(--text-muted);">
          已跳过已有前置：{{ lastInstallReport.skippedExistingDependencies.join('、') }}
        </div>
        <button v-if="selectedItem.channel === 'shader'" class="btn-secondary px-3 py-2"
          @click="store.shaderTarget = lastInstallReport.primaryFileName; store.nav = 'shaders'">前往光影调参台</button>
      </div>

      <div class="space-y-2">
        <button
          @click="downloadToActiveInstance(selectedItem)"
          :disabled="busyAction || savingVault"
          class="btn-primary w-full py-3 text-xs flex items-center justify-center gap-1.5"
        >
          <Download class="w-4 h-4" />
          <span>{{ busyAction ? '正在解析前置并下载...' : (selectedItem.channel === 'modpack' ? '一键安装为独立实例' : '下载到当前实例（自动补全缺失前置）') }}</span>
        </button>
        <button
          @click="saveToVault(selectedItem)"
          :disabled="busyAction || savingVault"
          class="btn-secondary w-full py-2.5 text-xs flex items-center justify-center gap-1.5"
        >
          <Archive class="w-4 h-4" />
          <span>{{ savingVault ? t('vault.savingToVault') : t('vault.saveToVault') }}</span>
        </button>
      </div>
    </div>
  </div>
</template>
