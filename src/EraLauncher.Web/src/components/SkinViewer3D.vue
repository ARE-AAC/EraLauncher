<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { t } from '../i18n'
import { dialogApi } from '../api/app'
import { skinsApi } from '../api/accounts'
import type { PeerSkinSyncStatus } from '../api/contracts'
import { onMounted, onBeforeUnmount, ref, watch } from 'vue'
import * as skinview3d from 'skinview3d'
import { Upload, Footprints, Pause, Search, Shirt, Users, Sparkles } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'

const props = defineProps<{ heroGlass?: boolean }>()
const store = useAppStore()
const canvasRef = ref<HTMLCanvasElement | null>(null)
const isWalking = ref(false)
const armModel = ref<'classic' | 'slim'>('classic')
const lookupName = ref('')
const showQuickSearch = ref(false)
const busy = ref(false)
const peerSync = ref<PeerSkinSyncStatus | null>(null)
const installingSync = ref(false)
let syncSeq = 0

let viewer: skinview3d.SkinViewer | null = null

function buildDefaultKnightSkinDataUrl(): string {
  const c = document.createElement('canvas')
  c.width = 64
  c.height = 64
  const ctx = c.getContext('2d')!
  ctx.fillStyle = '#334155'
  ctx.fillRect(0, 0, 64, 64)
  ctx.fillStyle = '#f1c7a6'
  ctx.fillRect(8, 8, 8, 8)
  ctx.fillStyle = '#5c4033'
  ctx.fillRect(8, 8, 8, 2)
  ctx.fillStyle = '#1e293b'
  ctx.fillRect(9, 11, 2, 1)
  ctx.fillRect(13, 11, 2, 1)
  ctx.fillStyle = '#4f46e5'
  ctx.fillRect(20, 20, 8, 12)
  ctx.fillStyle = '#fbbf24'
  ctx.fillRect(23, 22, 2, 6)
  ctx.fillRect(22, 24, 4, 2)
  ctx.fillStyle = '#6366f1'
  ctx.fillRect(44, 20, 4, 12)
  ctx.fillRect(36, 52, 4, 12)
  ctx.fillStyle = '#1e293b'
  ctx.fillRect(4, 20, 4, 12)
  ctx.fillRect(20, 52, 4, 12)
  return c.toDataURL('image/png')
}

function applyTexture() {
  if (!viewer) return
  const src = store.activeSkinDataUrl || buildDefaultKnightSkinDataUrl()
  const model = armModel.value === 'slim' ? 'slim' : 'default'
  viewer.loadSkin(src, { model }).catch(() => {
    viewer?.loadSkin(buildDefaultKnightSkinDataUrl(), { model })
  })
}

async function toggleArmModel() {
  armModel.value = armModel.value === 'classic' ? 'slim' : 'classic'
  if (store.activeAccount && bridge.isHostAvailable) {
    await skinsApi.setModel({ accountId: store.activeAccount.id, model: armModel.value }).catch(() => {})
    await store.reloadAccounts()
  }
}

function toggleAnimation() {
  isWalking.value = !isWalking.value
  if (!viewer) return
  viewer.animation = isWalking.value ? new skinview3d.WalkingAnimation() : new skinview3d.IdleAnimation()
  if (viewer.animation) viewer.animation.speed = isWalking.value ? 0.85 : 0.65
}

async function importLocalPng() {
  const accountId = store.activeAccount?.id
  if (!accountId || busy.value) return
  try {
    const picked = await dialogApi.pickFile({
      title: t('dialog.skin'),
      filter: t('dialog.skinPng') + '|*.png'
    })
    if (!picked.path || accountId !== store.activeAccount?.id) return
    busy.value = true
    const res = await skinsApi.importLocal({
      accountId,
      pngPath: picked.path,
      model: armModel.value
    })
    if (store.activeAccount?.id !== accountId) return
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '导入皮肤失败', 'error')
      return
    }
    await store.reloadAccounts()
    if (store.activeAccount?.id !== accountId) return
    store.showNotice('已应用本地皮肤', 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '换肤失败', 'error')
  } finally {
    busy.value = false
  }
}

async function fetchOnlineSkin() {
  const accountId = store.activeAccount?.id
  if (!accountId || !lookupName.value.trim() || busy.value) return
  busy.value = true
  try {
    const res = await skinsApi.fetchByName({
      accountId,
      username: lookupName.value.trim()
    })
    if (store.activeAccount?.id !== accountId) return
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '未找到该正版玩家皮肤', 'error')
      return
    }
    armModel.value = res.model === 'slim' ? 'slim' : 'classic'
    await store.reloadAccounts()
    if (store.activeAccount?.id !== accountId) return
    showQuickSearch.value = false
    store.showNotice(`已套用「${lookupName.value.trim()}」的皮肤`, 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '获取在线皮肤失败', 'error')
  } finally {
    busy.value = false
  }
}

async function refreshPeerSync() {
  const instanceId = store.activeInstance?.id
  if (!instanceId || !bridge.isHostAvailable) {
    peerSync.value = null
    return
  }
  const seq = ++syncSeq
  try {
    const status = await skinsApi.peerSyncStatus({ instanceId })
    if (seq === syncSeq && store.activeInstance?.id === instanceId) peerSync.value = status
  } catch {
    if (seq === syncSeq) peerSync.value = null
  }
}

async function enablePeerSync() {
  const instanceId = store.activeInstance?.id
  if (!instanceId || installingSync.value) return
  installingSync.value = true
  try {
    const status = await skinsApi.installPeerSync({ instanceId })
    if (store.activeInstance?.id === instanceId) peerSync.value = status
    await store.reloadInstances()
    store.showNotice(t('skin.peerSyncInstalledNotice', { file: status.installedFileName || status.bundledFileName }), 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || t('skin.peerSyncLocalOnly'), 'error')
  } finally {
    installingSync.value = false
  }
}

onMounted(() => {
  if (!canvasRef.value) return
  armModel.value = store.activeAccount?.skinModel === 'slim' ? 'slim' : 'classic'
  viewer = new skinview3d.SkinViewer({
    canvas: canvasRef.value,
    width: 196,
    height: 220,
    skin: store.activeSkinDataUrl || buildDefaultKnightSkinDataUrl()
  })
  viewer.fov = 44
  viewer.zoom = 0.88
  viewer.autoRotate = false
  viewer.animation = new skinview3d.IdleAnimation()
  viewer.animation.speed = 0.65
  refreshPeerSync()
})

onBeforeUnmount(() => {
  viewer?.dispose()
  viewer = null
})

watch(() => [store.activeSkinDataUrl, armModel.value], () => applyTexture())
watch(() => store.activeAccount?.skinModel, (m) => {
  armModel.value = m === 'slim' ? 'slim' : 'classic'
})
watch(() => [store.activeInstance?.id, store.activeInstance?.modCount, store.activeAccount?.type], () => refreshPeerSync())
</script>

<template>
  <div
    class="w-full flex flex-col p-3 transition"
    :class="props.heroGlass
      ? 'rounded-[22px] bg-slate-950/38 backdrop-blur-xl border border-white/18 text-white shadow-2xl'
      : 'surface-card'"
  >
    <div class="relative w-full flex justify-center cursor-grab active:cursor-grabbing rounded-2xl overflow-hidden">
      <canvas ref="canvasRef" :title="store.activeAccount?.type === 'Offline' ? t('skin.offlineHint') : undefined" />
      <div class="absolute top-1 right-1 flex flex-col gap-1.5">
        <button
          @click="toggleAnimation"
          class="w-7 h-7 rounded-full flex items-center justify-center transition backdrop-blur-md"
          :class="props.heroGlass ? 'bg-white/14 hover:bg-white/25 text-white border border-white/15' : 'btn-secondary'"
          :title="isWalking ? '切换待机动作' : '切换行走动作'"
        >
          <Pause v-if="isWalking" class="w-3.5 h-3.5" />
          <Footprints v-else class="w-3.5 h-3.5" />
        </button>
        <button
          @click="toggleArmModel"
          class="px-2 h-7 rounded-full text-[10px] font-semibold transition backdrop-blur-md"
          :class="props.heroGlass ? 'bg-white/14 hover:bg-white/25 text-white border border-white/15' : 'btn-secondary'"
          title="切换 Steve 粗臂 / Alex 细臂"
        >
          {{ armModel === 'slim' ? '细臂' : '粗臂' }}
        </button>
      </div>
      <div
        class="absolute bottom-1 text-[10px] pointer-events-none"
        :class="props.heroGlass ? 'text-white/60' : ''"
        :style="!props.heroGlass ? { color: 'var(--text-muted)' } : {}"
      >
        拖拽 360° 旋转角色
      </div>
    </div>

    <div v-if="showQuickSearch" class="w-full flex gap-1.5 mt-2">
      <input
        v-model="lookupName"
        @keyup.enter="fetchOnlineSkin"
        placeholder="输入正版 ID..."
        class="flex-1 min-w-0 h-8 rounded-full px-3 text-xs outline-none"
        :class="props.heroGlass ? 'bg-white/15 border border-white/20 text-white placeholder:text-white/55' : 'field-control'"
      />
      <button @click="fetchOnlineSkin" :disabled="busy" class="btn-primary px-3 h-8 text-[11px] shrink-0">套用</button>
    </div>

    <div class="w-full grid grid-cols-3 gap-1.5 mt-2.5">
      <button
        @click="importLocalPng"
        :disabled="busy"
        class="py-1.5 rounded-full text-[11px] font-medium flex items-center justify-center gap-1 transition"
        :class="props.heroGlass ? 'bg-white/12 hover:bg-white/22 text-white border border-white/15' : 'btn-secondary'"
      >
        <Upload class="w-3 h-3" /> 本地
      </button>
      <button
        @click="showQuickSearch = !showQuickSearch"
        class="py-1.5 rounded-full text-[11px] font-medium flex items-center justify-center gap-1 transition"
        :class="props.heroGlass ? 'bg-white/12 hover:bg-white/22 text-white border border-white/15' : 'btn-secondary'"
      >
        <Search class="w-3 h-3" /> 查 ID
      </button>
      <button
        @click="store.openDownloadChannel('skin')"
        class="py-1.5 rounded-full text-[11px] font-semibold flex items-center justify-center gap-1 transition"
        :class="props.heroGlass ? 'bg-indigo-400/30 hover:bg-indigo-400/45 text-white border border-indigo-200/35' : 'btn-primary'"
      >
        <Shirt class="w-3 h-3" /> 皮肤库
      </button>
    </div>

    <div v-if="store.activeAccount?.type === 'Offline' && store.activeInstance" class="mt-2">
      <div
        v-if="peerSync?.installed"
        :title="t('skin.peerSyncActiveTip')"
        class="w-full py-1 px-2.5 rounded-full text-[10.5px] font-medium flex items-center justify-center gap-1.5 border"
        :class="props.heroGlass ? 'bg-emerald-400/18 border-emerald-300/35 text-emerald-100' : 'bg-emerald-500/10 border-emerald-500/30 text-emerald-600'"
      >
        <Users class="w-3 h-3 shrink-0" />
        <span class="truncate">{{ t('skin.peerSyncActive') }}</span>
      </div>
      <button
        v-else-if="peerSync?.supported"
        @click="enablePeerSync"
        :disabled="installingSync"
        :title="t('skin.peerSyncEnableTip')"
        class="w-full py-1 px-2.5 rounded-full text-[10.5px] font-medium flex items-center justify-center gap-1.5 border transition disabled:opacity-50"
        :class="props.heroGlass ? 'bg-amber-400/18 hover:bg-amber-400/28 border-amber-200/35 text-amber-100' : 'btn-secondary'"
      >
        <Sparkles class="w-3 h-3 shrink-0" />
        <span class="truncate">{{ installingSync ? t('skin.peerSyncInstalling') : t('skin.peerSyncEnable') }}</span>
      </button>
      <div
        v-else
        :title="t('skin.offlineHint')"
        class="w-full py-1 px-2.5 rounded-full text-[10px] flex items-center justify-center gap-1 border"
        :class="props.heroGlass ? 'bg-white/8 border-white/12 text-white/65' : 'border-transparent'"
        :style="!props.heroGlass ? { color: 'var(--text-muted)' } : {}"
      >
        <span class="truncate">{{ t('skin.peerSyncLocalOnly') }}</span>
      </div>
    </div>
  </div>
</template>
