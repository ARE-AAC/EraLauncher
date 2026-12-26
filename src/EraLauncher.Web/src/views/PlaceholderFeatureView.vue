<script setup lang="ts">
import { Clock } from 'lucide-vue-next'

defineProps<{ title: string; milestone: string; description: string; highlights: string[] }>()
</script>

<template>
  <div class="h-full flex items-center justify-center p-10">
    <div class="surface-card p-6 max-w-lg w-full space-y-4">
      <div class="inline-flex items-center gap-1.5 tag-badge font-mono">
        <Clock class="w-3 h-3" style="color: var(--accent);" /> 规划路线 · {{ milestone }}
      </div>
      <h2 class="text-lg font-semibold">{{ title }}</h2>
      <p class="text-xs leading-relaxed" style="color: var(--text-secondary);">{{ description }}</p>
      <ul class="space-y-2 text-xs pt-2 border-t" style="border-color: var(--border-subtle); color: var(--text-secondary);">
        <li v-for="(h, i) in highlights" :key="i" class="flex items-start gap-2">
          <span class="w-1.5 h-1.5 rounded-full mt-1.5 shrink-0" style="background: var(--accent);" />
          <span>{{ h }}</span>
        </li>
      </ul>
    </div>
  </div>
</template>
