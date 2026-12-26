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
  { id: 'mods', label: '热门模组 / 整合包' },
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
  <div class="h-full overflow-y-auto p-6">
    <div class="max-w-5xl mx-auto space-y-4">
      <div class="flex items-center justify-between gap-4">
        <div>
          <h2 class="text-lg font-semibold flex items-center gap-2">
            <Newspaper class="w-4 h-4" style="color: var(--accent);" />
            <span>MC 社区资讯中心</span>
          </h2>
          <p class="text-xs mt-0.5" style="color: var(--text-muted);">聚合 Mojang 官方动态、Modrinth 热门更新与自定义 HTTPS RSS</p>
        </div>

        <div class="flex items-center gap-2">
          <input
            v-model="newRssUrl"
            @keyup.enter="addRss"
            placeholder="添加自定义 RSS (https://...)"
            class="field-control w-56 px-3 text-xs"
          />
          <button @click="addRss" class="btn-secondary h-[34px] px-3 text-xs flex items-center gap-1">
            <Plus class="w-3.5 h-3.5" /> 订阅
          </button>
          <button @click="loadNews(true)" :disabled="loading" class="btn-secondary h-[34px] px-3 text-xs flex items-center gap-1.5">
            <RefreshCw class="w-3.5 h-3.5" :class="loading ? 'animate-spin' : ''" /> 刷新
          </button>
        </div>
      </div>

      <div class="flex gap-1.5">
        <button
          v-for="t in tabs"
          :key="t.id"
          @click="category = t.id; loadNews(false)"
          class="px-3 py-1.5 rounded-md text-xs font-medium border transition"
          :style="category === t.id
            ? { background: 'var(--bg-active)', borderColor: 'var(--accent)', color: 'var(--accent)', fontWeight: 600 }
            : { background: 'var(--bg-surface)', borderColor: 'var(--border-subtle)', color: 'var(--text-secondary)' }"
        >{{ t.label }}</button>
      </div>

      <div v-if="warnings.length" class="p-3 rounded-lg border text-xs" style="background: rgba(245,158,11,0.08); border-color: rgba(245,158,11,0.3); color: #b45309;">
        {{ warnings.join('；') }}
      </div>

      <!-- Headline -->
      <div
        v-if="headline"
        @click="openArticle(headline.url)"
        class="surface-card overflow-hidden grid grid-cols-5 cursor-pointer transition hover:border-[var(--border-strong)]"
      >
        <div class="col-span-2 h-48" style="background: var(--bg-subtle);">
          <img v-if="headline.imageUrl" :src="headline.imageUrl" class="w-full h-full object-cover" />
        </div>
        <div class="col-span-3 p-5 flex flex-col justify-between">
          <div>
            <div class="text-[11px] font-semibold" style="color: var(--accent);">{{ headline.sourceName }} · {{ headline.publishedUtc?.slice(0, 10) }}</div>
            <h3 class="text-base font-semibold mt-1.5">{{ headline.title }}</h3>
            <p class="text-xs mt-2 leading-relaxed line-clamp-3" style="color: var(--text-secondary);">{{ headline.summary }}</p>
          </div>
          <div class="text-xs flex items-center gap-1 mt-3 font-medium" style="color: var(--accent);">
            <span>阅读原文</span>
            <ExternalLink class="w-3.5 h-3.5" />
          </div>
        </div>
      </div>

      <!-- Magazine Cards -->
      <div class="grid grid-cols-3 gap-3.5">
        <div
          v-for="item in restItems"
          :key="item.id"
          @click="openArticle(item.url)"
          class="surface-card overflow-hidden cursor-pointer transition hover:border-[var(--border-strong)] flex flex-col"
        >
          <div v-if="item.imageUrl" class="h-32 overflow-hidden" style="background: var(--bg-subtle);">
            <img :src="item.imageUrl" class="w-full h-full object-cover" />
          </div>
          <div class="p-4 flex-1 flex flex-col justify-between gap-2">
            <div>
              <div class="text-[10.5px]" style="color: var(--text-muted);">{{ item.sourceName }} · {{ item.publishedUtc?.slice(0, 10) }}</div>
              <div class="font-semibold text-xs mt-1 line-clamp-2">{{ item.title }}</div>
              <p class="text-[11.5px] mt-1.5 line-clamp-2" style="color: var(--text-secondary);">{{ item.summary }}</p>
            </div>
            <div class="text-[11px] flex items-center gap-1 pt-2 font-medium" style="color: var(--accent);">
              <span>前往查看</span>
              <ExternalLink class="w-3 h-3" />
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
