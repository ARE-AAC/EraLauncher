<script setup lang="ts">
import { formatZhDownloads } from './display'
import { errorMessage } from '../../api/bridge'
import { appApi } from '../../api/app'
import { skinsApi } from '../../api/accounts'
import { computed, ref, onMounted } from 'vue'
import { Search, ExternalLink, RotateCcw, Heart } from 'lucide-vue-next'
import { useAppStore } from '../../stores/appStore'
import { t } from '../../i18n'
import EraSelect, { type SelectOptionGroup } from '../EraSelect.vue'
import EraPagination from '../EraPagination.vue'

import type { SkinItem } from '../../api/contracts'
const store = useAppStore()
const topAnchor = ref<HTMLElement | null>(null)
const skinSortGroups = computed<SelectOptionGroup[]>(() => [
  { options: [{ value: 'likes', label: t('skin.sortLikes') }, { value: 'time', label: t('skin.sortTime') }] }
])

const skinFilterGroups = computed<SelectOptionGroup[]>(() => [
  { options: [{ value: 'skin', label: t('skin.filterSkin') }, { value: 'cape', label: t('skin.filterCape') }] }
])

// Filters
const query = ref('')
const skinSort = ref<'likes' | 'time'>('likes')
const skinFilter = ref<'skin' | 'cape'>('skin')
const skinPage = ref(1)
const skinHasMore = ref(false)
const skinTotalPages = ref<number | undefined>(undefined)
const skinTotalCount = ref<number | undefined>(undefined)
const skins = ref<SkinItem[]>([])
const loading = ref(false)
let requestSeq = 0

async function runSearch(resetPage = true) {
  if (resetPage) skinPage.value = 1
  const seq = ++requestSeq
  loading.value = true
  try {
    const res = await skinsApi.gallery({
      query: query.value,
      page: skinPage.value,
      sort: skinSort.value,
      filter: skinFilter.value
    })
    if (seq !== requestSeq) return
    skins.value = res.items || []
    skinHasMore.value = Boolean(res.hasMore)
    skinTotalPages.value = typeof res.totalPages === 'number' && res.totalPages > 0 ? res.totalPages : undefined
    skinTotalCount.value = typeof res.totalCount === 'number' && res.totalCount > 0 ? res.totalCount : undefined
  } catch (e) {
    if (seq !== requestSeq) return
    store.showNotice(errorMessage(e) || '加载资源失败', 'error')
  } finally {
    if (seq === requestSeq) loading.value = false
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
  const accountId = store.activeAccount?.id
  if (!accountId) {
    store.showNotice('请先选择玩家账号', 'error')
    return
  }
  try {
    const res = await skinsApi.applyRemote({
      accountId,
      textureUrl: skin.textureUrl,
      model: skin.model
    })
    if (store.activeAccount?.id !== accountId) return
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '应用皮肤失败', 'error')
      return
    }
    await store.reloadAccounts()
    if (store.activeAccount?.id !== accountId) return
    store.showNotice(`已穿戴皮肤「${skin.name}」，返回「启动」页可 3D 旋转查看`, 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '应用皮肤失败', 'error')
  }
}

function goToPage(nextPage: number) {
  skinPage.value = Math.max(1, Math.trunc(nextPage))
  topAnchor.value?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  runSearch(false)
}

onMounted(() => runSearch(true))
</script>

<template>
  <div ref="topAnchor" class="surface-card p-4 space-y-3">
    <div class="grid grid-cols-12 gap-2.5 items-center">
      <div class="col-span-6 relative">
        <Search class="w-4 h-4 absolute left-3.5 top-1/2 -translate-y-1/2 opacity-45" />
        <input
          v-model="query"
          @keyup.enter="runSearch(true)"
          :placeholder="t('skin.searchPlaceholder')"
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
        <button @click="runSearch(true)" class="btn-primary flex-1 h-[38px] text-xs">{{ t('common.search') }}</button>
        <button @click="resetFilters" class="btn-secondary w-[38px] h-[38px] flex items-center justify-center" :title="t('common.reset')"><RotateCcw class="w-3.5 h-3.5" /></button>
      </div>
    </div>
  </div>

  <div v-if="loading" class="text-center py-20 text-xs" style="color: var(--text-muted);">{{ t('skin.loading') }}</div>
  <div v-else-if="skins.length === 0" class="surface-card text-center py-16 px-6 space-y-3 text-xs" style="color: var(--text-muted);">
    <div>{{ skinPage > 1 ? t('skin.emptyPage', { page: skinPage }) : t('skin.emptyFirst') }}</div>
    <div v-if="skinPage > 1" class="flex items-center justify-center gap-2">
      <button type="button" class="btn-secondary px-3.5 py-1.5" @click="goToPage(skinPage - 1)">{{ t('skin.backToPrev') }}</button>
      <button type="button" class="btn-primary px-3.5 py-1.5" @click="goToPage(1)">{{ t('skin.backToFirst') }}</button>
    </div>
  </div>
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
          <span class="tag-badge shrink-0 ml-1">{{ s.model === 'slim' ? t('skin.slim') : t('skin.classic') }}</span>
        </div>
      </div>

      <div class="flex gap-1.5">
        <button @click="applyGallerySkin(s)" class="btn-primary flex-1 py-1.5 text-xs">{{ t('skin.apply') }}</button>
        <button @click="openUrl(s.sourceUrl)" class="btn-secondary w-8 py-1.5 flex items-center justify-center" :title="t('skin.sourcePage')">
          <ExternalLink class="w-3.5 h-3.5" />
        </button>
      </div>
    </div>
  </div>

  <EraPagination
    v-if="!loading && (skins.length > 0 || skinPage > 1)"
    :page="skinPage"
    :total-pages="skinTotalPages"
    :total-count="skinTotalCount"
    :has-more="skinHasMore"
    :unit="t('skin.unit')"
    :disabled="loading"
    @change="goToPage"
  />
</template>
