<script setup lang="ts">
import type { NewsItem } from '../api/contracts'
import { errorMessage } from '../api/bridge'
import { appApi } from '../api/app'
import { newsApi } from '../api/multiplayer'
import { ref, onMounted, computed } from 'vue'
import { RefreshCw, ExternalLink, Newspaper, Plus } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { t } from '../i18n'

const store = useAppStore()
const category = ref('all')
const items = ref<NewsItem[]>([])
const warnings = ref<string[]>([])
const loading = ref(false)
const newRssUrl = ref('')

const tabs = computed(() => [
  { id: 'all', label: t('news.tabAll') },
  { id: 'official', label: t('news.tabOfficial') },
  { id: 'mods', label: t('news.tabMods') },
  { id: 'rss', label: t('news.tabRss') }
])

const headline = computed(() => items.value[0] || null)
const restItems = computed(() => items.value.slice(1))

async function loadNews(force = false) {
  loading.value = true
  try {
    const res = await newsApi.feed({ category: category.value, forceRefresh: force })
    items.value = res.items || []
    warnings.value = res.sourceWarnings || []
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
  await loadNews(true)
}

async function openArticle(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

onMounted(() => loadNews(false))
</script>

<template>
  <div class="h-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-[1220px] mx-auto space-y-5">
      <div class="flex items-center justify-between gap-4 flex-wrap">
        <div
          class="inline-flex items-center gap-1 p-1.5 rounded-full border backdrop-blur-xl shadow-sm"
          style="background: var(--bg-surface); border-color: var(--border-subtle);"
        >
          <button
            v-for="t in tabs"
            :key="t.id"
            @click="category = t.id; loadNews(false)"
            class="h-8 px-4 rounded-full text-xs font-medium transition hover:bg-[var(--bg-hover)]"
            :style="category === t.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >{{ t.label }}</button>
        </div>

        <div class="flex items-center gap-2">
          <input
            v-model="newRssUrl"
            @keyup.enter="addRss"
            :placeholder="t('news.rssPlaceholder')"
            class="field-control w-56 px-3.5 text-xs"
          />
          <button @click="addRss" class="btn-secondary h-[38px] px-4 text-xs flex items-center gap-1">
            <Plus class="w-3.5 h-3.5" /> {{ t('news.subscribe') }}
          </button>
          <button @click="loadNews(true)" :disabled="loading" class="btn-secondary h-[38px] px-4 text-xs flex items-center gap-1.5">
            <RefreshCw class="w-3.5 h-3.5" :class="loading ? 'animate-spin' : ''" /> {{ t('common.refresh') }}
          </button>
        </div>
      </div>

      <div v-if="warnings.length" class="p-3.5 rounded-2xl border text-xs" style="background: rgba(245,158,11,0.09); border-color: rgba(245,158,11,0.3); color: #b45309;">
        {{ warnings.join('；') }}
      </div>

      <!-- Headline -->
      <div
        v-if="headline"
        @click="openArticle(headline.url)"
        class="surface-card surface-card-lift overflow-hidden grid grid-cols-5 cursor-pointer"
      >
        <div class="col-span-2 h-56" style="background: var(--bg-subtle);">
          <img v-if="headline.imageUrl" :src="headline.imageUrl" class="w-full h-full object-cover" />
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
          <div v-if="item.imageUrl" class="h-36 overflow-hidden" style="background: var(--bg-subtle);">
            <img :src="item.imageUrl" class="w-full h-full object-cover" />
          </div>
          <div class="p-4 flex-1 flex flex-col justify-between gap-2.5">
            <div>
              <div class="text-[10.5px]" style="color: var(--text-muted);">{{ item.sourceName }} · {{ item.publishedUtc?.slice(0, 10) }}</div>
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
    </div>
  </div>
</template>
