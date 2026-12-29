<script setup lang="ts">
import { formatZhDownloads } from './display'
import { errorMessage } from '../../api/bridge'
import { appApi } from '../../api/app'
import { discoverApi } from '../../api/discover'
import { ref, onActivated, onDeactivated, onBeforeUnmount, watch, computed } from 'vue'
import { Search, ExternalLink, Download, RotateCcw, FolderInput, Clock, Globe } from 'lucide-vue-next'
import { useAppStore, type DownloadChannel } from '../../stores/appStore'
import EraSelect, { type SelectOptionGroup } from '../EraSelect.vue'
import EraPagination from '../EraPagination.vue'
import EraVersionPicker from '../EraVersionPicker.vue'
import FeaturedPacksStrip from '../FeaturedPacksStrip.vue'

import type { ResourceItem } from '../../api/contracts'
import { categoryGroupsByChannel, sortGroups } from './filters'
import ResourceDetailModal from './ResourceDetailModal.vue'

const store = useAppStore()
const emit = defineEmits<{ (e: 'open-import'): void }>()
const channel = computed({
  get: () => store.downloadChannel,
  set: (v: DownloadChannel) => { store.downloadChannel = v }
})

const loaderGroups = computed<SelectOptionGroup[]>(() => {
  if (channel.value === 'shader') {
    return [{
      options: [
        { value: 'all', label: '全部加载器' },
        { value: 'iris', label: 'Iris' },
        { value: 'optifine', label: 'OptiFine' }
      ]
    }]
  }
  return [{
    options: [
      { value: 'all', label: '全部加载器' },
      { value: 'neoforge', label: 'NeoForge' },
      { value: 'fabric', label: 'Fabric' },
      { value: 'forge', label: 'Forge' },
      { value: 'quilt', label: 'Quilt' }
    ]
  }]
})

const query = ref('')
const mcVersion = ref('')
const loader = ref('all')
const category = ref('all')
const sort = ref('downloads')
const page = ref(1)
const pageSize = 20
const totalHits = ref(0)
const totalPages = computed(() => Math.max(1, Math.min(500, Math.ceil(totalHits.value / pageSize))))
const loading = ref(false)
const items = ref<ResourceItem[]>([])
const detail = ref<InstanceType<typeof ResourceDetailModal>>()
function openDetail(item: ResourceItem) {
  if (visible && items.value.includes(item)) void detail.value?.openDetail(item)
}
function download(item: ResourceItem) {
  if (visible && items.value.includes(item)) void detail.value?.downloadToActiveInstance(item)
}
function goToPage(nextPage: number) { page.value = nextPage; runSearch(false) }

let ticket = 0
async function runSearch(resetPage = true) {
  if (resetPage) page.value = 1
  const requested = ++ticket
  loading.value = true
  try {
    const res = await discoverApi.search({
      channel: channel.value,
      query: query.value,
      mcVersion: mcVersion.value.trim() || undefined,
      loader: loader.value !== 'all' ? loader.value : undefined,
      category: category.value !== 'all' ? category.value : undefined,
      sort: sort.value,
      limit: pageSize,
      offset: (page.value - 1) * pageSize
    })
    if (requested !== ticket) return
    items.value = res.items || []
    totalHits.value = res.totalHits || 0
  } catch (e) {
    if (requested !== ticket) return
    store.showNotice(errorMessage(e) || '加载资源失败', 'error')
  } finally {
    if (requested === ticket) loading.value = false
  }
}

function resetFilters() {
  query.value = ''
  mcVersion.value = ''
  loader.value = 'all'
  category.value = 'all'
  sort.value = 'downloads'
  runSearch(true)
}

async function openUrl(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

function formatRelativeTime(iso?: string) {
  if (!iso) return ''
  const diffMs = Date.now() - new Date(iso).getTime()
  const hours = Math.max(1, Math.floor(diffMs / 3600000))
  if (hours < 24) return `${hours} 小时前`
  const days = Math.floor(hours / 24)
  if (days < 30) return `${days} 天前`
  const months = Math.floor(days / 30)
  if (months < 12) return `${months} 个月前`
  return `${Math.floor(months / 12)} 年前`
}

const RESOURCE_CHANNELS = new Set<DownloadChannel>(['mod', 'modpack', 'datapack', 'resourcepack', 'shader'])
const target = computed(() => {
  const i = store.activeInstance
  return JSON.stringify([i?.id, i?.mcVersion, i?.loaderType])
})
let visible = false
let stale = true
let lastChannel = channel.value

function invalidate() {
  ++ticket
  detail.value?.close()
  items.value = []
  totalHits.value = 0
  loading.value = false
  stale = true
}

function refreshTarget() {
  if (!visible || !stale || !RESOURCE_CHANNELS.has(channel.value)) return
  stale = false
  const instance = store.activeInstance
  mcVersion.value = instance?.mcVersion ?? ''
  const type = instance?.loaderType.toLowerCase()
  loader.value = channel.value === 'mod' && type && type !== 'vanilla' ? type : 'all'
  void runSearch(true)
}

watch(target, () => {
  invalidate()
  refreshTarget()
}, { flush: 'sync' })
watch(channel, next => {
  if (!RESOURCE_CHANNELS.has(next) || next === lastChannel) return
  lastChannel = next
  category.value = 'all'
  invalidate()
  refreshTarget()
})
onActivated(() => { visible = true; refreshTarget() })
onDeactivated(() => { visible = false })
onBeforeUnmount(() => { visible = false; ++ticket })
</script>

<template>
  <!-- Cloud-Driven Featured Modpacks Spotlight (Modpack Channel Only) -->
  <FeaturedPacksStrip v-if="channel === 'modpack'" mode="spotlight" />

  <!-- Soft Rounded Filter Capsule -->
  <div class="surface-card p-4 space-y-3">
    <div class="grid grid-cols-12 gap-2.5 items-center">
      <div class="col-span-6 relative">
        <Search class="w-4 h-4 absolute left-3.5 top-1/2 -translate-y-1/2 opacity-45" />
        <input
          v-model="query"
          @keyup.enter="runSearch(true)"
          placeholder="支持中文或英文搜索（如 钠 / 机械动力 / 农夫乐事）..."
          class="field-control w-full pl-9 pr-3 text-xs"
        />
      </div>

      <div class="col-span-3">
        <EraSelect :model-value="sort" :groups="sortGroups" @update:model-value="sort = $event; runSearch(true)" />
      </div>

      <div class="col-span-3">
        <EraSelect
          :model-value="category"
          :groups="categoryGroupsByChannel[channel] || [{ options: [{ value: 'all', label: '全部类型' }] }]"
          @update:model-value="category = $event; runSearch(true)"
        />
      </div>

      <div :class="(channel === 'mod' || channel === 'modpack' || channel === 'shader') ? 'col-span-6' : 'col-span-9'">
        <EraVersionPicker v-model="mcVersion" :versions="store.officialReleaseVersions" @commit="runSearch(true)" />
      </div>

      <div v-if="channel === 'mod' || channel === 'modpack' || channel === 'shader'" class="col-span-3">
        <EraSelect :model-value="loader" :groups="loaderGroups" @update:model-value="loader = $event; runSearch(true)" />
      </div>

      <div class="col-span-3 flex items-center gap-2">
        <button @click="runSearch(true)" class="btn-primary flex-1 h-[38px] text-xs">搜索资源</button>
        <button @click="resetFilters" class="btn-secondary h-[38px] w-[38px] flex items-center justify-center" title="重置条件">
          <RotateCcw class="w-3.5 h-3.5" />
        </button>
      </div>
    </div>

    <div class="flex items-center justify-between text-[11px]">
      <div class="flex items-center gap-2">
        <button v-if="channel === 'modpack'" @click="emit('open-import')" class="btn-secondary px-3.5 py-1 text-[11px] flex items-center gap-1.5">
          <FolderInput class="w-3.5 h-3.5" /> 导入本地整合包 (PCL2 / MR / CF)
        </button>
      </div>
      <button
        v-if="store.activeInstance && mcVersion !== store.activeInstance.mcVersion"
        @click="mcVersion = store.activeInstance.mcVersion; runSearch(true)"
        class="font-semibold hover:underline"
        style="color: var(--accent);"
      >
        一键匹配当前实例版本 ({{ store.activeInstance.mcVersion }})
      </button>
    </div>
  </div>

  <!-- Floating Individual Organic Resource Cards -->
  <div v-if="loading" class="text-center py-20 text-xs" style="color: var(--text-muted);">正在检索 Modrinth 社区资源...</div>
  <div v-else class="space-y-2.5">
    <div
      v-for="item in items"
      :key="item.projectId"
      @click="openDetail(item)"
      class="surface-card surface-card-lift px-4 py-3.5 flex items-center gap-4 cursor-pointer"
    >
      <img
        v-if="item.iconUrl"
        :src="item.iconUrl"
        class="w-12 h-12 rounded-2xl object-cover shrink-0 border shadow-sm"
        style="border-color: var(--border-subtle); background: var(--bg-subtle);"
      />
      <div v-else class="w-12 h-12 rounded-2xl flex items-center justify-center shrink-0 font-bold text-xs border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">MC</div>

      <div class="flex-1 min-w-0 space-y-1">
        <div class="flex items-center gap-1.5 flex-wrap">
          <span class="font-bold text-[14px]">
            <template v-if="item.chineseTitle">{{ item.chineseTitle }} <span class="font-normal text-xs" style="color: var(--text-muted);">| {{ item.title }}</span></template>
            <template v-else>{{ item.title }}</template>
          </span>
          <span v-for="tag in (item.chineseCategories || []).slice(0, 4)" :key="tag" class="tag-badge">{{ tag }}</span>
        </div>

        <p class="text-xs truncate" style="color: var(--text-secondary);">{{ item.description }}</p>

        <div class="flex items-center gap-3 text-[11px] flex-wrap pt-0.5" style="color: var(--text-muted);">
          <span v-if="item.loaders?.length" class="font-medium">{{ item.loaders.join(' / ') }} · {{ item.versionRange }}</span>
          <span v-else>{{ item.versionRange }}</span>
          <span class="inline-flex items-center gap-1"><Download class="w-3 h-3 opacity-70" /> {{ formatZhDownloads(item.downloads) }}</span>
          <span v-if="item.dateModified" class="inline-flex items-center gap-1"><Clock class="w-3 h-3 opacity-70" /> {{ formatRelativeTime(item.dateModified) }}</span>
          <span class="inline-flex items-center gap-1"><Globe class="w-3 h-3 opacity-70" /> {{ item.sourceName }}</span>

          <div class="flex items-center gap-1 ml-1" @click.stop>
            <button
              v-for="link in item.externalLinks"
              :key="link.platform"
              @click="openUrl(link.url)"
              class="tag-badge hover:border-[var(--accent)] inline-flex items-center gap-0.5 transition"
            >
              <span>{{ link.label }}</span>
              <ExternalLink class="w-2.5 h-2.5 opacity-60" />
            </button>
          </div>
        </div>
      </div>

      <button
        @click.stop="download(item)"
        :disabled="detail?.busyAction"
        class="btn-primary px-4 py-2 text-xs shrink-0 flex items-center gap-1.5"
      >
        <Download class="w-3.5 h-3.5" />
        <span>{{ channel === 'modpack' ? '安装' : '下载' }}</span>
      </button>
    </div>
  </div>

  <!-- Pagination -->
  <EraPagination
    v-if="!loading && totalHits > pageSize"
    :page="page"
    :total-pages="totalPages"
    :total-count="totalHits"
    unit="个资源"
    :disabled="loading"
    @change="goToPage"
  />
  <ResourceDetailModal ref="detail" :mc-version="mcVersion" :loader="loader" />
</template>
