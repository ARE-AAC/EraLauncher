<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ChevronLeft, ChevronRight } from 'lucide-vue-next'

const props = withDefaults(defineProps<{
  page: number
  totalPages?: number
  hasMore?: boolean
  totalCount?: number
  unit?: string
  disabled?: boolean
}>(), {
  unit: '项',
  disabled: false
})

const emit = defineEmits<{ (e: 'change', page: number): void }>()

const jumpText = ref(String(props.page))
watch(() => props.page, value => { jumpText.value = String(value) })

const bounded = computed(() => typeof props.totalPages === 'number' && props.totalPages > 0)
const maxPage = computed(() => bounded.value ? props.totalPages! : Number.MAX_SAFE_INTEGER)
const canNext = computed(() => bounded.value ? props.page < maxPage.value : Boolean(props.hasMore))

const visiblePages = computed<(number | 'ellipsis-left' | 'ellipsis-right')[]>(() => {
  if (!bounded.value) return []
  const total = maxPage.value
  const current = props.page
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1)

  const items: (number | 'ellipsis-left' | 'ellipsis-right')[] = [1]
  const start = Math.max(2, current - 1)
  const end = Math.min(total - 1, current + 1)
  if (start > 2) items.push('ellipsis-left')
  for (let p = start; p <= end; p++) items.push(p)
  if (end < total - 1) items.push('ellipsis-right')
  items.push(total)
  return items
})

function go(target: number) {
  if (props.disabled) return
  const normalized = Math.max(1, Math.min(maxPage.value, Math.trunc(target)))
  jumpText.value = String(normalized)
  if (normalized !== props.page) emit('change', normalized)
}

function submitJump() {
  const parsed = Number.parseInt(jumpText.value.trim(), 10)
  if (!Number.isFinite(parsed) || parsed < 1) {
    jumpText.value = String(props.page)
    return
  }
  go(parsed)
}
</script>

<template>
  <div class="flex flex-wrap items-center justify-between gap-3 pt-3 border-t text-xs" style="border-color:var(--border-subtle)">
    <span class="font-mono" style="color:var(--text-muted)">
      <template v-if="bounded">第 {{ page }} / {{ maxPage }} 页</template>
      <template v-else>第 {{ page }} 页</template>
      <template v-if="typeof totalCount === 'number' && totalCount > 0">
        · 共 {{ totalCount.toLocaleString() }} {{ unit }}
      </template>
    </span>

    <div class="flex flex-wrap items-center gap-1.5">
      <button
        type="button"
        class="btn-secondary inline-flex items-center gap-1 px-2.5 py-1.5"
        :disabled="disabled || page <= 1"
        @click="go(page - 1)"
      >
        <ChevronLeft class="w-3.5 h-3.5" />上一页
      </button>

      <template v-for="entry in visiblePages" :key="String(entry)">
        <span v-if="typeof entry !== 'number'" class="px-1.5 select-none" style="color:var(--text-muted)">…</span>
        <button
          v-else
          type="button"
          class="min-w-[30px] px-2 py-1.5 rounded-xl font-mono transition-colors"
          :class="entry === page ? 'btn-primary' : 'btn-secondary'"
          :disabled="disabled"
          @click="go(entry)"
        >{{ entry }}</button>
      </template>

      <button
        type="button"
        class="btn-secondary inline-flex items-center gap-1 px-2.5 py-1.5"
        :disabled="disabled || !canNext"
        @click="go(page + 1)"
      >
        下一页<ChevronRight class="w-3.5 h-3.5" />
      </button>

      <form class="inline-flex items-center gap-1.5 ml-1" @submit.prevent="submitJump">
        <span style="color:var(--text-muted)">跳至</span>
        <input
          v-model="jumpText"
          type="number"
          min="1"
          :max="bounded ? maxPage : undefined"
          inputmode="numeric"
          aria-label="跳转页码"
          class="field-control w-16 px-2 py-1 text-center font-mono text-xs"
          :disabled="disabled"
        />
        <span style="color:var(--text-muted)">页</span>
        <button type="submit" class="btn-secondary px-2.5 py-1.5" :disabled="disabled">跳转</button>
      </form>
    </div>
  </div>
</template>
