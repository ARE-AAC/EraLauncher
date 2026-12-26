<script setup lang="ts">
import { Sparkles } from 'lucide-vue-next'

defineProps<{ title: string; milestone: string; description: string; highlights: string[] }>()
</script>

<template>
  <div class="h-full flex items-center justify-center p-10">
    <div class="glass-panel rounded-3xl p-8 max-w-xl w-full space-y-5">
      <div class="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-semibold" style="background: var(--era-accent-soft); color: var(--era-accent);">
        <Sparkles class="w-3.5 h-3.5" /> 规划路线 · {{ milestone }}
      </div>
      <h2 class="text-2xl font-bold">{{ title }}</h2>
      <p class="text-sm text-[var(--era-muted)] leading-relaxed">{{ description }}</p>
      <ul class="space-y-2 text-xs text-[var(--era-text)]/90">
        <li v-for="(h, i) in highlights" :key="i" class="flex items-start gap-2">
          <span style="color: var(--era-accent);">◆</span>
          <span>{{ h }}</span>
        </li>
      </ul>
    </div>
  </div>
</template>
