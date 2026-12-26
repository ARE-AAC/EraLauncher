<script setup lang="ts">
import { onMounted, onBeforeUnmount, ref, watch } from 'vue'
import * as skinview3d from 'skinview3d'
import { Upload, Footprints, Pause, Search, Shirt } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'

const store = useAppStore()
const canvasRef = ref<HTMLCanvasElement | null>(null)
const isWalking = ref(false)
const armModel = ref<'classic' | 'slim'>('classic')
const lookupName = ref('')
const showQuickSearch = ref(false)
const busy = ref(false)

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
  ctx.fillStyle = '#1d4ed8'
  ctx.fillRect(20, 20, 8, 12)
  ctx.fillStyle = '#fbbf24'
  ctx.fillRect(23, 22, 2, 6)
  ctx.fillRect(22, 24, 4, 2)
  ctx.fillStyle = '#3b82f6'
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
    await bridge.call('skins.setModel', { accountId: store.activeAccount.id, model: armModel.value }).catch(() => {})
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
  if (!store.activeAccount) return
  try {
    const picked = await bridge.call<{ path: string | null }>('dialog.pickFile', {
      title: '选择 Minecraft 皮肤图片 (PNG)',
      filter: 'PNG 皮肤图片|*.png'
    })
    if (!picked.path) return
    busy.value = true
    const res = await bridge.call<any>('skins.importLocal', {
      accountId: store.activeAccount.id,
      pngPath: picked.path,
      model: armModel.value
    })
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '导入皮肤失败', 'error')
      return
    }
    store.activeSkinDataUrl = res.dataUrl
    store.showNotice('已应用本地皮肤！', 'success')
  } catch (e: any) {
    store.showNotice(e.message || '换肤失败', 'error')
  } finally {
    busy.value = false
  }
}

async function fetchOnlineSkin() {
  if (!store.activeAccount || !lookupName.value.trim()) return
  busy.value = true
  try {
    const res = await bridge.call<any>('skins.fetchByName', {
      accountId: store.activeAccount.id,
      username: lookupName.value.trim()
    })
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '未找到该正版玩家皮肤', 'error')
      return
    }
    armModel.value = res.model === 'slim' ? 'slim' : 'classic'
    store.activeSkinDataUrl = res.dataUrl
    showQuickSearch.value = false
    store.showNotice(`已套用「${lookupName.value.trim()}」的皮肤`, 'success')
  } catch (e: any) {
    store.showNotice(e.message || '获取在线皮肤失败', 'error')
  } finally {
    busy.value = false
  }
}

onMounted(() => {
  if (!canvasRef.value) return
  armModel.value = store.activeAccount?.skinModel === 'slim' ? 'slim' : 'classic'
  viewer = new skinview3d.SkinViewer({
    canvas: canvasRef.value,
    width: 210,
    height: 232,
    skin: store.activeSkinDataUrl || buildDefaultKnightSkinDataUrl()
  })
  viewer.fov = 44
  viewer.zoom = 0.88
  viewer.autoRotate = false
  viewer.animation = new skinview3d.IdleAnimation()
  viewer.animation.speed = 0.65
})

onBeforeUnmount(() => {
  viewer?.dispose()
  viewer = null
})

watch(() => [store.activeSkinDataUrl, armModel.value], () => applyTexture())
watch(() => store.activeAccount?.skinModel, (m) => {
  if (m) armModel.value = m
})
</script>

<template>
  <div class="w-full flex flex-col items-center">
    <div class="relative w-full flex justify-center cursor-grab active:cursor-grabbing rounded-2xl py-1" style="background: var(--era-chip-bg);">
      <canvas ref="canvasRef" />
      <div class="absolute top-2 right-2 flex flex-col gap-1">
        <button
          @click="toggleAnimation"
          class="w-7 h-7 rounded-lg era-card flex items-center justify-center hover:scale-105 transition"
          :title="isWalking ? '切换待机动作' : '切换行走动作'"
        >
          <Pause v-if="isWalking" class="w-3.5 h-3.5" />
          <Footprints v-else class="w-3.5 h-3.5" />
        </button>
        <button
          @click="toggleArmModel"
          class="px-1.5 h-7 rounded-lg era-card text-[10px] font-semibold hover:scale-105 transition"
          title="切换 Steve 粗臂 / Alex 细臂"
        >
          {{ armModel === 'slim' ? '细臂' : '粗臂' }}
        </button>
      </div>
      <div class="absolute bottom-1.5 text-[10px] text-[var(--era-muted)] pointer-events-none">拖拽旋转预览</div>
    </div>

    <div v-if="showQuickSearch" class="w-full flex gap-1.5 mt-2">
      <input
        v-model="lookupName"
        @keyup.enter="fetchOnlineSkin"
        placeholder="输入正版玩家 ID..."
        class="flex-1 era-input rounded-lg px-2.5 py-1.5 text-xs"
      />
      <button @click="fetchOnlineSkin" :disabled="busy" class="px-2.5 py-1.5 rounded-lg accent-btn text-xs">套用</button>
    </div>

    <div class="w-full grid grid-cols-3 gap-1.5 mt-2.5">
      <button @click="importLocalPng" :disabled="busy" class="py-1.5 rounded-lg era-chip hover:opacity-80 text-[11px] font-medium flex items-center justify-center gap-1 transition">
        <Upload class="w-3 h-3" /> 本地
      </button>
      <button @click="showQuickSearch = !showQuickSearch" class="py-1.5 rounded-lg era-chip hover:opacity-80 text-[11px] font-medium flex items-center justify-center gap-1 transition">
        <Search class="w-3 h-3" /> 查 ID
      </button>
      <button
        @click="store.openDownloadChannel('skin')"
        class="py-1.5 rounded-lg text-[11px] font-semibold flex items-center justify-center gap-1 transition"
        style="background: var(--era-accent-soft); color: var(--era-accent);"
      >
        <Shirt class="w-3 h-3" /> 皮肤库
      </button>
    </div>
  </div>
</template>
