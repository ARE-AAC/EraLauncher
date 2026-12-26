<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount, nextTick } from 'vue'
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
const triggerRef = ref<HTMLElement | null>(null)
const menuRef = ref<HTMLElement | null>(null)
const menuStyle = ref<Record<string, string>>({})

const currentLabel = computed(() => {
  for (const g of props.groups) {
    const found = g.options.find((o) => o.value === props.modelValue)
    if (found) return found.label
  }
  return props.placeholder || props.modelValue || '请选择'
})

function updatePosition() {
  if (!triggerRef.value) return
  const rect = triggerRef.value.getBoundingClientRect()
  const maxMenuHeight = 296
  const spaceBelow = window.innerHeight - rect.bottom - 12
  const openUp = spaceBelow < 180 && rect.top > spaceBelow
  const width = Math.max(rect.width, 196)
  const left = Math.min(rect.left, window.innerWidth - width - 12)

  if (openUp) {
    menuStyle.value = {
      position: 'fixed',
      left: `${Math.max(8, left)}px`,
      bottom: `${window.innerHeight - rect.top + 6}px`,
      width: `${width}px`,
      maxHeight: `${Math.min(maxMenuHeight, rect.top - 16)}px`,
      zIndex: '9999'
    }
  } else {
    menuStyle.value = {
      position: 'fixed',
      left: `${Math.max(8, left)}px`,
      top: `${rect.bottom + 6}px`,
      width: `${width}px`,
      maxHeight: `${Math.min(maxMenuHeight, Math.max(160, spaceBelow))}px`,
      zIndex: '9999'
    }
  }
}

async function toggleOpen() {
  open.value = !open.value
  if (open.value) {
    await nextTick()
    updatePosition()
  }
}

function pick(val: string) {
  emit('update:modelValue', val)
  open.value = false
}

function onDocMouseDown(e: MouseEvent) {
  if (!open.value) return
  const t = e.target as Node
  if (triggerRef.value?.contains(t) || menuRef.value?.contains(t)) return
  open.value = false
}

function onWindowEvent() {
  if (open.value) updatePosition()
}

onMounted(() => {
  document.addEventListener('mousedown', onDocMouseDown)
  window.addEventListener('resize', onWindowEvent)
  window.addEventListener('scroll', onWindowEvent, true)
})

onBeforeUnmount(() => {
  document.removeEventListener('mousedown', onDocMouseDown)
  window.removeEventListener('resize', onWindowEvent)
  window.removeEventListener('scroll', onWindowEvent, true)
})
</script>

<template>
  <div ref="triggerRef" class="relative" :class="widthClass || 'w-full'">
    <button
      type="button"
      @click="toggleOpen"
      class="w-full px-3.5 flex items-center justify-between gap-2 text-left transition"
      :class="[
        darkGlass ? 'h-10 text-xs font-medium border border-white/20 bg-white/12 hover:bg-white/18 text-white backdrop-blur-md' : 'field-control',
        pill ? '!rounded-full' : ''
      ]"
    >
      <span class="truncate">{{ currentLabel }}</span>
      <ChevronDown class="w-3.5 h-3.5 shrink-0 opacity-70 transition-transform duration-200" :class="open ? 'rotate-180' : ''" />
    </button>

    <Teleport to="body">
      <div
        v-if="open"
        ref="menuRef"
        :style="menuStyle"
        class="popover-panel overflow-y-auto p-1.5"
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
    </Teleport>
  </div>
</template>
