<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import { RefreshCw, ExternalLink, Newspaper, Plus } from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'

const store = useAppStore()
const category = ref('all')
const items = ref<any[]>([])
const warnings = ref<string[]>([])
const loading = ref(false)
const newRssUrl = ref('')

const tabs = [
  { id: 'all', label: '全部资讯' },
  { id: 'official', label: 'Minecraft 官方' },
  { id: 'mods', label: '热门模组/整合包动态' },
  { id: 'rss', label: '自定义 RSS' }
]

const headline = computed(() => items.value[0] || null)
const restItems = computed(() => items.value.slice(1))

async function loadNews(force = false) {
  loading.value = true
  try {
    const res = await bridge.call<any>('news.feed', { category: category.value, forceRefresh: force })
    items.value = res.items || []
    warnings.value = res.sourceWarnings || []
  } catch (e: any) {
    store.showNotice(e.message || '加载社区资讯失败', 'error')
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
  await bridge.call('app.openExternalUrl', { url }).catch(() => {})
}

onMounted(() => loadNews(false))
</script>

<template>
  <div class="h-full overflow-y-auto p-7 space-y-6">
    <div class="flex items-center justify-between gap-4">
      <div>
        <h2 class="text-2xl font-bold flex items-center gap-2">
          <Newspaper class="w-6 h-6" style="color: var(--era-accent);" />
          MC 社区资讯中心
        </h2>
        <p class="text-xs text-[var(--era-muted)] mt-1">自动聚合 Mojang 官方动态、Modrinth 热门新秀与自定义 RSS（本地缓存秒开，M3 支持一键离线中译）</p>
      </div>

      <div class="flex items-center gap-2">
        <input
          v-model="newRssUrl"
          @keyup.enter="addRss"
          placeholder="添加自定义 RSS 订阅 (https://...)"
          class="w-60 bg-black/25 border border-white/10 rounded-xl px-3 py-1.5 text-xs outline-none"
        />
        <button @click="addRss" class="px-3 py-1.5 rounded-xl bg-white/10 hover:bg-white/15 text-xs flex items-center gap-1">
          <Plus class="w-3.5 h-3.5" /> 订阅
        </button>
        <button @click="loadNews(true)" :disabled="loading" class="px-3 py-1.5 rounded-xl glass-panel hover:bg-white/10 text-xs flex items-center gap-1.5">
          <RefreshCw class="w-3.5 h-3.5" :class="loading ? 'animate-spin' : ''" /> 刷新
        </button>
      </div>
    </div>

    <div class="flex gap-1.5">
      <button
        v-for="t in tabs"
        :key="t.id"
        @click="category = t.id; loadNews(false)"
        class="px-3.5 py-1.5 rounded-xl text-xs font-medium transition"
        :class="category === t.id ? 'bg-white/15 text-white' : 'bg-white/5 text-[var(--era-muted)] hover:text-white'"
      >{{ t.label }}</button>
    </div>

    <div v-if="warnings.length" class="p-3 rounded-xl bg-amber-500/10 border border-amber-500/25 text-xs text-amber-200">
      {{ warnings.join('；') }}
    </div>

    <!-- Hero Magazine Headline -->
    <div
      v-if="headline"
      @click="openArticle(headline.url)"
      class="glass-panel rounded-2xl overflow-hidden grid grid-cols-5 cursor-pointer hover:border-white/25 transition"
    >
      <div class="col-span-2 h-52 bg-black/40">
        <img v-if="headline.imageUrl" :src="headline.imageUrl" class="w-full h-full object-cover" />
      </div>
      <div class="col-span-3 p-6 flex flex-col justify-between">
        <div>
          <div class="text-[11px] font-semibold" style="color: var(--era-accent);">{{ headline.sourceName }} · {{ headline.publishedUtc?.slice(0, 10) }}</div>
          <h3 class="text-xl font-bold mt-2">{{ headline.title }}</h3>
          <p class="text-xs text-[var(--era-muted)] mt-2.5 leading-relaxed line-clamp-3">{{ headline.summary }}</p>
        </div>
        <div class="text-xs flex items-center gap-1 opacity-80 mt-4">
          <span>阅读原文</span>
          <ExternalLink class="w-3.5 h-3.5" />
        </div>
      </div>
    </div>

    <!-- Multi-Column Magazine Cards -->
    <div class="grid grid-cols-3 gap-4">
      <div
        v-for="item in restItems"
        :key="item.id"
        @click="openArticle(item.url)"
        class="glass-panel rounded-2xl overflow-hidden cursor-pointer hover:-translate-y-0.5 transition flex flex-col"
      >
        <div v-if="item.imageUrl" class="h-32 bg-black/35 overflow-hidden">
          <img :src="item.imageUrl" class="w-full h-full object-cover" />
        </div>
        <div class="p-4 flex-1 flex flex-col justify-between gap-2">
          <div>
            <div class="text-[10px] text-[var(--era-muted)]">{{ item.sourceName }} · {{ item.publishedUtc?.slice(0, 10) }}</div>
            <div class="font-semibold text-sm mt-1 line-clamp-2">{{ item.title }}</div>
            <p class="text-xs text-[var(--era-muted)] mt-1.5 line-clamp-2">{{ item.summary }}</p>
          </div>
          <div class="text-[11px] flex items-center gap-1 opacity-75 pt-2">
            <span>前往查看</span>
            <ExternalLink class="w-3 h-3" />
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
