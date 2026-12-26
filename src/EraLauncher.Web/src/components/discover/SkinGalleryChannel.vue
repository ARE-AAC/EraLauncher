<script setup lang="ts">
import { formatZhDownloads } from './display'
import { errorMessage } from '../../api/bridge'
import { appApi } from '../../api/app'
import { skinsApi } from '../../api/accounts'
import { ref, onMounted } from 'vue'
import { Search, ExternalLink, RotateCcw, Heart } from 'lucide-vue-next'
import { useAppStore } from '../../stores/appStore'
import EraSelect, { type SelectOptionGroup } from '../EraSelect.vue'

import type { SkinItem } from '../../api/contracts'
const store = useAppStore()
const skinSortGroups: SelectOptionGroup[] = [
  { options: [{ value: 'likes', label: '按热度 / 点赞最多' }, { value: 'time', label: '按最新上传' }] }
]

const skinFilterGroups: SelectOptionGroup[] = [
  { options: [{ value: 'skin', label: '角色皮肤' }, { value: 'cape', label: '披风材质' }] }
]

// Filters
const query = ref('')
const skinSort = ref<'likes' | 'time'>('likes')
const skinFilter = ref<'skin' | 'cape'>('skin')
const skinPage = ref(1)
const skinHasMore = ref(false)
const skins = ref<SkinItem[]>([])
const loading = ref(false)
async function runSearch(resetPage = true) {
  if (resetPage) skinPage.value = 1
  loading.value = true
  try {
    const res = await skinsApi.gallery({
      query: query.value,
      page: skinPage.value,
      sort: skinSort.value,
      filter: skinFilter.value
    })
    skins.value = res.items || []
    skinHasMore.value = Boolean(res.hasMore)
  } catch (e) {
    store.showNotice(errorMessage(e) || '加载资源失败', 'error')
  } finally {
    loading.value = false
  }
}

function resetFilters() {
  query.value = ''
  skinSort.value = 'likes'
  skinFilter.value = 'skin'
  runSearch(true)
}

async function openUrl(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

async function applyGallerySkin(skin: SkinItem) {
  if (!store.activeAccount) {
    store.showNotice('请先选择玩家账号', 'error')
    return
  }
  try {
    const res = await skinsApi.applyRemote({
      accountId: store.activeAccount.id,
      textureUrl: skin.textureUrl,
      model: skin.model
    })
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '应用皮肤失败', 'error')
      return
    }
    store.activeSkinDataUrl = res.dataUrl
    await store.reloadAccounts()
    store.showNotice(`已穿戴皮肤「${skin.name}」，返回「启动」页可 3D 旋转查看`, 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '应用皮肤失败', 'error')
  }
}

onMounted(() => runSearch(true))
</script>

<template>
  <div class="surface-card p-4 space-y-3">
    <div class="grid grid-cols-12 gap-2.5 items-center">
      <div class="col-span-6 relative">
        <Search class="w-4 h-4 absolute left-3.5 top-1/2 -translate-y-1/2 opacity-45" />
        <input
          v-model="query"
          @keyup.enter="runSearch(true)"
          placeholder="搜索 LittleSkin 社区皮肤（如 骑士 / 少女 / 猫耳 / 中世纪）..."
          class="field-control w-full pl-9 pr-3 text-xs"
        />
      </div>
      <div class="col-span-2">
        <EraSelect :model-value="skinSort" :groups="skinSortGroups" @update:model-value="skinSort = $event as typeof skinSort; runSearch(true)" />
      </div>
      <div class="col-span-2">
        <EraSelect :model-value="skinFilter" :groups="skinFilterGroups" @update:model-value="skinFilter = $event as typeof skinFilter; runSearch(true)" />
      </div>
      <div class="col-span-2 flex gap-1.5">
        <button @click="runSearch(true)" class="btn-primary flex-1 h-[38px] text-xs">搜索</button>
        <button @click="resetFilters" class="btn-secondary w-[38px] h-[38px] flex items-center justify-center" title="重置"><RotateCcw class="w-3.5 h-3.5" /></button>
      </div>
    </div>
  </div>

  <div v-if="loading" class="text-center py-20 text-xs" style="color: var(--text-muted);">正在加载 LittleSkin 海量 3D 皮肤...</div>
  <div v-else-if="skins.length === 0" class="text-center py-20 text-xs" style="color: var(--text-muted);">没有找到匹配的皮肤，换个关键词试试吧</div>
  <div v-else class="grid grid-cols-5 gap-4">
    <div
      v-for="s in skins"
      :key="s.id"
      class="surface-card surface-card-lift p-3.5 flex flex-col justify-between gap-3"
    >
      <div>
        <div
          class="h-44 rounded-2xl flex items-center justify-center overflow-hidden mb-2.5 relative border"
          style="background: radial-gradient(circle at 50% 45%, var(--accent-soft), var(--bg-subtle)); border-color: var(--border-subtle);"
        >
          <img :src="s.previewUrl || s.textureUrl" :alt="s.name" loading="lazy" class="h-40 object-contain drop-shadow" />
          <span class="absolute top-2 right-2 px-2 py-0.5 rounded-full bg-black/55 backdrop-blur text-white text-[10px] flex items-center gap-1">
            <Heart class="w-2.5 h-2.5 fill-rose-400 text-rose-400" /> {{ formatZhDownloads(s.likes || 0) }}
          </span>
        </div>
        <div class="font-semibold text-xs truncate" :title="s.name">{{ s.name }}</div>
        <div class="text-[11px] mt-0.5 flex items-center justify-between" style="color: var(--text-muted);">
          <span class="truncate">{{ s.author }}</span>
          <span class="tag-badge shrink-0 ml-1">{{ s.model === 'slim' ? '细臂' : '粗臂' }}</span>
        </div>
      </div>

      <div class="flex gap-1.5">
        <button @click="applyGallerySkin(s)" class="btn-primary flex-1 py-1.5 text-xs">穿戴试穿</button>
        <button @click="openUrl(s.sourceUrl)" class="btn-secondary w-8 py-1.5 flex items-center justify-center" title="原站页面">
          <ExternalLink class="w-3.5 h-3.5" />
        </button>
      </div>
    </div>
  </div>

  <div v-if="skins.length > 0" class="flex items-center justify-center gap-3 pt-2">
    <button @click="if (skinPage > 1) { skinPage--; runSearch(false) }" :disabled="skinPage <= 1" class="btn-secondary px-4 py-1.5 text-xs">上一页</button>
    <span class="text-xs font-mono" style="color: var(--text-muted);">第 {{ skinPage }} 页</span>
    <button @click="skinPage++; runSearch(false)" :disabled="!skinHasMore" class="btn-secondary px-4 py-1.5 text-xs">下一页</button>
  </div>
</template>
