<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { Newspaper, ExternalLink } from 'lucide-vue-next'
import type { NewsItem } from '../api/contracts'
import { appApi } from '../api/app'
import { newsApi } from '../api/multiplayer'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'
import { t } from '../i18n'

const store = useAppStore()
const recentNews = ref<NewsItem[]>([])
const failedImages = ref<Record<string, boolean>>({})
async function openUrl(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

onMounted(async () => {
  if (!bridge.isHostAvailable) return
  try {
    const res = await newsApi.feed({ category: 'all', forceRefresh: false })
    const all = res.items || []
    // Show a balanced spotlight across official, changelog, loader, and community mods
    const picked: NewsItem[] = []
    for (const cat of ['official', 'changelog', 'loader', 'mods', 'visuals']) {
      const hit = all.find((x) => x.category === cat && !picked.includes(x))
      if (hit && picked.length < 4) picked.push(hit)
    }
    for (const item of all) {
      if (picked.length >= 4) break
      if (!picked.includes(item)) picked.push(item)
    }
    recentNews.value = picked
  } catch {}
})
</script>

<template>
  <!-- Left (7 cols): Community News Magazine Feed -->
  <div class="col-span-7 surface-card p-5 space-y-3.5">
    <div class="flex items-center justify-between">
      <div class="font-semibold text-sm flex items-center gap-2">
        <Newspaper class="w-4 h-4" style="color: var(--accent);" />
        <span>{{ t('play.communityNews') }}</span>
      </div>
      <button @click="store.nav = 'news'" class="text-xs font-medium hover:underline" style="color: var(--accent);">
        {{ t('play.moreNews') }}
      </button>
    </div>

    <div v-if="recentNews.length === 0" class="text-xs py-8 text-center" style="color: var(--text-muted);">
      {{ t('play.loadingNews') }}
    </div>

    <div v-else class="grid grid-cols-2 gap-3">
      <div
        v-for="item in recentNews"
        :key="item.id"
        @click="openUrl(item.url)"
        class="flex gap-3 p-2.5 rounded-2xl border cursor-pointer transition-all duration-200 hover:-translate-y-0.5 hover:border-[var(--border-strong)] items-center"
        style="background: var(--bg-subtle); border-color: var(--border-subtle);"
      >
        <img
          v-if="item.imageUrl && !failedImages[item.id]"
          :src="item.imageUrl"
          @error="failedImages[item.id] = true"
          class="w-12 h-12 rounded-xl object-cover shrink-0 border"
          style="border-color: var(--border-subtle); background: var(--bg-surface-solid);"
        />
        <div
          v-else
          class="w-12 h-12 rounded-xl shrink-0 flex items-center justify-center border"
          style="background: var(--accent-soft); border-color: var(--border-subtle); color: var(--accent);"
        >
          <Newspaper class="w-4 h-4" />
        </div>
        <div class="min-w-0 flex-1">
          <div class="text-xs font-semibold line-clamp-2 leading-snug">{{ item.title }}</div>
          <div class="text-[10.5px] flex items-center gap-1.5 mt-1" style="color: var(--text-muted);">
            <span class="truncate">{{ item.sourceName }}</span>
            <span>·</span>
            <span class="shrink-0">{{ item.publishedUtc?.slice(5, 10) }}</span>
          </div>
        </div>
        <ExternalLink class="w-3.5 h-3.5 opacity-45 shrink-0" />
      </div>
    </div>
  </div>
</template>
