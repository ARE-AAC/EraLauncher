<script setup lang="ts">
import type { NewsItem } from '../api/contracts'
import { errorMessage } from '../api/bridge'
import { appApi } from '../api/app'
import { newsApi } from '../api/multiplayer'
import { ref, onMounted, computed, watch } from 'vue'
import { RefreshCw, ExternalLink, Newspaper, Plus, Search, ChevronDown } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { t } from '../i18n'

const store = useAppStore()
const category = ref('all')
const query = ref('')
const allItems = ref<NewsItem[]>([])
const warnings = ref<string[]>([])
const loading = ref(false)
const newRssUrl = ref('')
const visibleCount = ref(24)
const failedImages = ref<Record<string, boolean>>({})

const categoryCounts = computed(() => {
  const counts: Record<string, number> = { all: allItems.value.length }
  for (const item of allItems.value) {
    const cat = item.category || 'official'
    counts[cat] = (counts[cat] || 0) + 1
  }
  return counts
})

const tabs = computed(() => [
  { id: 'all', label: t('news.tabAll') },
  { id: 'official', label: t('news.tabOfficial') },
  { id: 'changelog', label: t('news.tabChangelog') },
  { id: 'loader', label: t('news.tabLoader') },
  { id: 'mods', label: t('news.tabMods') },
  { id: 'visuals', label: t('news.tabVisuals') },
  { id: 'rss', label: t('news.tabRss') }
])

const filteredItems = computed(() => {
  const q = query.value.trim().toLowerCase()
  return allItems.value.filter((item) => {
    if (category.value !== 'all' && item.category !== category.value) return false
    if (!q) return true
    return item.title.toLowerCase().includes(q)
      || item.summary.toLowerCase().includes(q)
      || item.sourceName.toLowerCase().includes(q)
  })
})

const headline = computed(() => filteredItems.value[0] || null)
const restItems = computed(() => filteredItems.value.slice(1, visibleCount.value + 1))
const remainingCount = computed(() => Math.max(0, filteredItems.value.length - 1 - restItems.value.length))

watch([category, query], () => {
  visibleCount.value = 24
})

async function loadNews(force = false) {
  loading.value = true
  try {
    const res = await newsApi.feed({ category: 'all', forceRefresh: force })
    allItems.value = res.items || []
    warnings.value = res.sourceWarnings || []
    failedImages.value = {}
  } catch (e) {
    store.showNotice(errorMessage(e) || '加载社区资讯失败', 'error')
  } finally {
    loading.value = false
  }
}

async function addRss() {
  const url = newRssUrl.value.trim()
  if (!url.startsWith('https://')) {
    store.showNotice('请输入合法的 HTTPS RSS/Atom 订阅地址', 'error')
    return
  }
  store.config.customNewsRssUrls = Array.from(new Set([...(store.config.customNewsRssUrls || []), url]))
  await store.saveConfig()
  newRssUrl.value = ''
  category.value = 'rss'
  await loadNews(true)
}

async function openArticle(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

onMounted(() => loadNews(false))
</script>

<template>
  <div class="h-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-[1480px] mx-auto space-y-4">
      <!-- Category Pills + Search + RSS Subscribe -->
      <div class="flex items-center justify-between gap-3 flex-wrap">
        <div
          class="inline-flex items-center gap-1 p-1.5 rounded-full border backdrop-blur-xl shadow-sm flex-wrap"
          style="background: var(--bg-surface); border-color: var(--border-subtle);"
        >
          <button
            v-for="tab in tabs"
            :key="tab.id"
            @click="category = tab.id"
            class="h-8 px-3.5 rounded-full text-xs font-medium transition hover:bg-[var(--bg-hover)] inline-flex items-center gap-1.5"
            :style="category === tab.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >
            <span>{{ tab.label }}</span>
            <span
              v-if="categoryCounts[tab.id]"
              class="text-[10px] px-1.5 py-0.2 rounded-full font-mono"
              style="background: var(--bg-subtle); color: var(--text-muted);"
            >{{ categoryCounts[tab.id] }}</span>
          </button>
        </div>

        <div class="flex items-center gap-2 flex-wrap">
          <div class="relative">
            <Search class="w-3.5 h-3.5 absolute left-3 top-1/2 -translate-y-1/2 opacity-50" />
            <input
              v-model="query"
              :placeholder="t('news.searchPlaceholder')"
              class="field-control w-48 pl-8 pr-3 text-xs"
            />
          </div>
          <input
            v-model="newRssUrl"
            @keyup.enter="addRss"
            :placeholder="t('news.rssPlaceholder')"
            class="field-control w-52 px-3.5 text-xs"
          />
          <button @click="addRss" class="btn-secondary h-[38px] px-3.5 text-xs flex items-center gap-1">
            <Plus class="w-3.5 h-3.5" /> {{ t('news.subscribe') }}
          </button>
          <button @click="loadNews(true)" :disabled="loading" class="btn-secondary h-[38px] px-3.5 text-xs flex items-center gap-1.5">
            <RefreshCw class="w-3.5 h-3.5" :class="loading ? 'animate-spin' : ''" /> {{ t('common.refresh') }}
          </button>
        </div>
      </div>

      <div class="flex items-center justify-between text-[11px] px-1" style="color: var(--text-muted);">
        <span>{{ t('news.summaryBar', { count: filteredItems.length, total: allItems.length }) }}</span>
        <span v-if="warnings.length" class="truncate max-w-[60%] text-amber-500" :title="warnings.join('；')">
          {{ t('news.partialWarning', { count: warnings.length }) }}
        </span>
      </div>

      <div v-if="loading && allItems.length === 0" class="surface-card p-14 text-center text-xs" style="color: var(--text-muted);">
        {{ t('play.loadingNews') }}
      </div>

      <div v-else-if="filteredItems.length === 0" class="surface-card p-14 text-center text-xs" style="color: var(--text-muted);">
        {{ t('news.empty') }}
      </div>

      <template v-else>
        <!-- Headline -->
        <div
          v-if="headline"
          @click="openArticle(headline.url)"
          class="surface-card surface-card-lift overflow-hidden grid grid-cols-5 cursor-pointer"
        >
          <div class="col-span-2 h-56 flex items-center justify-center overflow-hidden" style="background: var(--bg-subtle);">
            <img
              v-if="headline.imageUrl && !failedImages[headline.id]"
              :src="headline.imageUrl"
              @error="failedImages[headline.id] = true"
              class="w-full h-full object-cover"
            />
            <Newspaper v-else class="w-12 h-12 opacity-25" style="color: var(--accent);" />
          </div>
          <div class="col-span-3 p-6 flex flex-col justify-between">
            <div>
              <div class="text-xs font-semibold flex items-center gap-1.5" style="color: var(--accent);">
                <Newspaper class="w-3.5 h-3.5" />
                <span>{{ headline.sourceName }} · {{ headline.publishedUtc?.slice(0, 10) }}</span>
              </div>
              <h3 class="text-xl font-bold mt-2 leading-snug">{{ headline.title }}</h3>
              <p class="text-xs mt-2.5 leading-relaxed line-clamp-3" style="color: var(--text-secondary);">{{ headline.summary }}</p>
            </div>
            <div class="text-xs flex items-center gap-1 mt-4 font-semibold" style="color: var(--accent);">
              <span>{{ t('news.readOriginal') }}</span>
              <ExternalLink class="w-3.5 h-3.5" />
            </div>
          </div>
        </div>

        <!-- Magazine Cards -->
        <div class="grid grid-cols-3 gap-4">
          <div
            v-for="item in restItems"
            :key="item.id"
            @click="openArticle(item.url)"
            class="surface-card surface-card-lift overflow-hidden cursor-pointer flex flex-col"
          >
            <div v-if="item.imageUrl && !failedImages[item.id]" class="h-36 overflow-hidden" style="background: var(--bg-subtle);">
              <img
                :src="item.imageUrl"
                @error="failedImages[item.id] = true"
                class="w-full h-full object-cover"
                loading="lazy"
              />
            </div>
            <div class="p-4 flex-1 flex flex-col justify-between gap-2.5">
              <div>
                <div class="text-[10.5px] flex items-center justify-between gap-2" style="color: var(--text-muted);">
                  <span class="truncate font-medium">{{ item.sourceName }}</span>
                  <span class="shrink-0 font-mono">{{ item.publishedUtc?.slice(0, 10) }}</span>
                </div>
                <div class="font-bold text-sm mt-1 line-clamp-2 leading-snug">{{ item.title }}</div>
                <p class="text-xs mt-1.5 line-clamp-2" style="color: var(--text-secondary);">{{ item.summary }}</p>
              </div>
              <div class="text-[11px] flex items-center gap-1 pt-2 font-semibold" style="color: var(--accent);">
                <span>{{ t('news.viewDetails') }}</span>
                <ExternalLink class="w-3 h-3" />
              </div>
            </div>
          </div>
        </div>

        <!-- Load More -->
        <div v-if="remainingCount > 0" class="flex justify-center pt-2">
          <button
            @click="visibleCount += 24"
            class="btn-secondary px-6 py-2 text-xs flex items-center gap-1.5"
          >
            <ChevronDown class="w-3.5 h-3.5" />
            <span>{{ t('news.loadMore', { count: remainingCount }) }}</span>
          </button>
        </div>
      </template>
    </div>
  </div>
</template>
