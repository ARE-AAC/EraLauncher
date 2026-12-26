<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount } from 'vue'
import { ChevronDown, Check } from 'lucide-vue-next'

export interface SelectOptionGroup {
  group?: string
  options: { value: string; label: string }[]
}

const props = defineProps<{
  modelValue: string
  groups: SelectOptionGroup[]
  placeholder?: string
  widthClass?: string
  pill?: boolean
  darkGlass?: boolean
}>()

const emit = defineEmits<{ (e: 'update:modelValue', v: string): void }>()

const open = ref(false)
const rootRef = ref<HTMLElement | null>(null)

const currentLabel = computed(() => {
  for (const g of props.groups) {
    const found = g.options.find((o) => o.value === props.modelValue)
    if (found) return found.label
  }
  return props.placeholder || props.modelValue || '请选择'
})

function pick(val: string) {
  emit('update:modelValue', val)
  open.value = false
}

function onDocClick(e: MouseEvent) {
  if (!open.value || !rootRef.value) return
  if (!rootRef.value.contains(e.target as Node)) open.value = false
}

onMounted(() => document.addEventListener('mousedown', onDocClick))
onBeforeUnmount(() => document.removeEventListener('mousedown', onDocClick))
</script>

<template>
  <div ref="rootRef" class="relative" :class="widthClass || 'w-full'">
    <button
      type="button"
      @click="open = !open"
      class="w-full px-3.5 flex items-center justify-between gap-2 text-left transition"
      :class="[
        darkGlass ? 'h-10 text-xs font-medium border border-white/20 bg-white/12 hover:bg-white/18 text-white backdrop-blur-md' : 'field-control',
        pill ? '!rounded-full' : ''
      ]"
    >
      <span class="truncate">{{ currentLabel }}</span>
      <ChevronDown class="w-3.5 h-3.5 shrink-0 opacity-70 transition-transform duration-200" :class="open ? 'rotate-180' : ''" />
    </button>

    <div
      v-if="open"
      class="popover-panel absolute left-0 right-0 top-[44px] z-50 max-h-72 overflow-y-auto p-1.5 min-w-[200px]"
    >
      <template v-for="(grp, gi) in groups" :key="gi">
        <div
          v-if="grp.group"
          class="px-3 pt-2 pb-1 text-[10.5px] font-semibold tracking-wide"
          style="color: var(--text-muted);"
        >
          {{ grp.group }}
        </div>
        <button
          v-for="opt in grp.options"
          :key="opt.value"
          type="button"
          @click="pick(opt.value)"
          class="w-full px-3 py-2 rounded-xl text-xs flex items-center justify-between gap-2 text-left transition hover:bg-[var(--bg-hover)]"
          :style="opt.value === modelValue
            ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
            : { color: 'var(--text-primary)' }"
        >
          <span class="truncate">{{ opt.label }}</span>
          <Check v-if="opt.value === modelValue" class="w-3.5 h-3.5 shrink-0" />
        </button>
      </template>
    </div>
  </div>
</template>
