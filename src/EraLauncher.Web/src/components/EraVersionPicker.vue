<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount } from 'vue'
import { ChevronDown, X, Check } from 'lucide-vue-next'

const props = defineProps<{
  modelValue: string
  versions: string[]
  placeholder?: string
}>()

const emit = defineEmits<{
  (e: 'update:modelValue', v: string): void
  (e: 'commit'): void
}>()

const open = ref(false)
const rootRef = ref<HTMLElement | null>(null)
const quickPicks = ['1.21.1', '1.20.1', '1.19.2', '1.18.2', '1.16.5', '1.12.2', '1.7.10']

const filteredVersions = computed(() => {
  const kw = props.modelValue.trim().toLowerCase()
  const base = props.versions.length > 0 ? props.versions : [
    '26.4.1', '26.4', '26.2', '26.1', '1.21.11', '1.21.8', '1.21.5', '1.21.4', '1.21.3', '1.21.1', '1.21',
    '1.20.6', '1.20.4', '1.20.2', '1.20.1', '1.20', '1.19.4', '1.19.3', '1.19.2', '1.18.2', '1.17.1',
    '1.16.5', '1.15.2', '1.14.4', '1.12.2', '1.8.9', '1.7.10'
  ]
  if (!kw) return base
  return base.filter((v) => v.toLowerCase().includes(kw))
})

function pick(v: string) {
  emit('update:modelValue', v)
  open.value = false
  emit('commit')
}

function clearVal() {
  emit('update:modelValue', '')
  emit('commit')
}

function onDocClick(e: MouseEvent) {
  if (!open.value || !rootRef.value) return
  if (!rootRef.value.contains(e.target as Node)) open.value = false
}

onMounted(() => document.addEventListener('mousedown', onDocClick))
onBeforeUnmount(() => document.removeEventListener('mousedown', onDocClick))
</script>

<template>
  <div ref="rootRef" class="relative w-full">
    <div class="field-control w-full px-3.5 flex items-center gap-1.5">
      <input
        :value="modelValue"
        @focus="open = true"
        @input="emit('update:modelValue', ($event.target as HTMLInputElement).value); open = true"
        @keyup.enter="open = false; emit('commit')"
        :placeholder="placeholder || '全部版本（支持输入或下拉选 100+ 正式版）'"
        class="flex-1 min-w-0 bg-transparent text-xs outline-none"
        style="color: var(--text-primary);"
      />
      <button v-if="modelValue" type="button" @click="clearVal" class="p-1 rounded-full hover:bg-[var(--bg-hover)] opacity-60">
        <X class="w-3 h-3" />
      </button>
      <button type="button" @click="open = !open" class="p-0.5 opacity-60">
        <ChevronDown class="w-3.5 h-3.5 transition-transform duration-200" :class="open ? 'rotate-180' : ''" />
      </button>
    </div>

    <div
      v-if="open"
      class="popover-panel absolute left-0 right-0 top-[44px] z-50 p-3 space-y-2.5"
    >
      <div>
        <div class="text-[10.5px] font-semibold px-1 pb-1.5" style="color: var(--text-muted);">常用热门版本</div>
        <div class="flex flex-wrap gap-1.5">
          <button
            type="button"
            @click="pick('')"
            class="px-2.5 py-1 rounded-full text-[11px] font-medium border transition"
            :style="!modelValue
              ? { background: 'var(--bg-active)', borderColor: 'var(--accent)', color: 'var(--accent)' }
              : { background: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)', color: 'var(--text-secondary)' }"
          >全部</button>
          <button
            v-for="qv in quickPicks"
            :key="qv"
            type="button"
            @click="pick(qv)"
            class="px-2.5 py-1 rounded-full text-[11px] font-medium border transition"
            :style="modelValue === qv
              ? { background: 'var(--bg-active)', borderColor: 'var(--accent)', color: 'var(--accent)' }
              : { background: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)', color: 'var(--text-secondary)' }"
          >{{ qv }}</button>
        </div>
      </div>

      <div class="border-t pt-2" style="border-color: var(--border-subtle);">
        <div class="text-[10.5px] font-semibold px-1 pb-1.5" style="color: var(--text-muted);">
          全部官方正式版（共 {{ filteredVersions.length }} 个）
        </div>
        <div class="max-h-52 overflow-y-auto grid grid-cols-3 gap-1 pr-0.5">
          <button
            v-for="v in filteredVersions"
            :key="v"
            type="button"
            @click="pick(v)"
            class="px-2.5 py-1.5 rounded-xl text-xs flex items-center justify-between transition hover:bg-[var(--bg-hover)]"
            :style="modelValue === v
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-primary)' }"
          >
            <span>{{ v }}</span>
            <Check v-if="modelValue === v" class="w-3 h-3 shrink-0" />
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
