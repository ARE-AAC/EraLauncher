<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Check, Search, Archive, RefreshCw } from 'lucide-vue-next'
import { vaultApi } from '../../api/vault'
import { bytes } from '../../api/packs'
import type { VaultDeployRef, VaultItem, VaultKind } from '../../api/contracts'
import { t } from '../../i18n'

const props = defineProps<{
  modelValue: VaultDeployRef[]
  fixedKind?: VaultKind | null
  compact?: boolean
}>()

const emit = defineEmits<{ (e: 'update:modelValue', value: VaultDeployRef[]): void }>()

const items = ref<VaultItem[]>([])
const loading = ref(false)
const activeKind = ref<VaultKind | 'all'>(props.fixedKind ?? 'all')
const query = ref('')

const tabs = computed<{ id: VaultKind | 'all'; label: string }[]>(() => [
  { id: 'all', label: t('vault.all') },
  { id: 'mod', label: t('vault.kindMod') },
  { id: 'shader', label: t('vault.kindShader') },
  { id: 'resourcepack', label: t('vault.kindResourcePack') },
  { id: 'map', label: t('vault.kindMap') }
])

const deployable = computed(() => items.value.filter((i) => i.kind !== 'modpack' && i.kind !== 'datapack'))

const filtered = computed(() => {
  const k = props.fixedKind ?? activeKind.value
  const q = query.value.trim().toLowerCase()
  return deployable.value.filter((i) => {
    if (k !== 'all' && i.kind !== k) return false
    if (!q) return true
    return (
      i.fileName.toLowerCase().includes(q)
      || i.displayName.toLowerCase().includes(q)
      || (i.loader ?? '').toLowerCase().includes(q)
    )
  })
})

function keyOf(kind: VaultKind, fileName: string): string {
  return `${kind}/${fileName}`
}

const selectedKeys = computed(() => new Set(props.modelValue.map((x) => keyOf(x.kind, x.fileName))))

function toggleItem(item: VaultItem) {
  const k = keyOf(item.kind, item.fileName)
  if (selectedKeys.value.has(k)) {
    emit('update:modelValue', props.modelValue.filter((x) => keyOf(x.kind, x.fileName) !== k))
  } else {
    emit('update:modelValue', [...props.modelValue, { kind: item.kind, fileName: item.fileName }])
  }
}

function selectAllVisible() {
  const next = new Map<string, VaultDeployRef>()
  for (const existing of props.modelValue) next.set(keyOf(existing.kind, existing.fileName), existing)
  for (const item of filtered.value) next.set(keyOf(item.kind, item.fileName), { kind: item.kind, fileName: item.fileName })
  emit('update:modelValue', Array.from(next.values()))
}

function clearSelection() {
  emit('update:modelValue', [])
}

function kindBadge(kind: VaultKind): string {
  if (kind === 'mod') return t('vault.kindMod')
  if (kind === 'shader') return t('vault.kindShader')
  if (kind === 'resourcepack') return t('vault.kindResourcePack')
  if (kind === 'datapack') return t('vault.kindDataPack')
  return t('vault.kindMap')
}

let revision = 0
async function load() {
  const ticket = ++revision
  loading.value = true
  try {
    const next = await vaultApi.list({ kind: props.fixedKind ?? 'all' })
    if (ticket === revision) items.value = next
  } catch {
    if (ticket === revision) items.value = []
  } finally {
    if (ticket === revision) loading.value = false
  }
}

watch(() => props.fixedKind, (next) => {
  items.value = []
  clearSelection()
  activeKind.value = next ?? 'all'
  void load()
})

onMounted(() => { void load() })
defineExpose({ load })
</script>

<template>
  <div class="rounded-2xl border p-3.5 space-y-2.5" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
    <div class="flex items-center justify-between gap-2 flex-wrap">
      <div class="flex items-center gap-1.5 text-xs font-semibold">
        <Archive class="w-3.5 h-3.5" style="color: var(--accent);" />
        <span>{{ t('vault.preinstallTitle') }}</span>
        <span v-if="modelValue.length > 0" class="tag-badge text-[10px]" style="color: var(--accent); background: var(--bg-active);">
          {{ t('vault.selectedCount', { count: modelValue.length }) }}
        </span>
      </div>
      <div class="flex items-center gap-1.5">
        <button v-if="filtered.length > 0" type="button" class="btn-ghost px-2 py-1 text-[11px]" @click="selectAllVisible">{{ t('vault.selectAll') }}</button>
        <button v-if="modelValue.length > 0" type="button" class="btn-ghost px-2 py-1 text-[11px]" @click="clearSelection">{{ t('vault.clearSelection') }}</button>
        <button type="button" class="btn-ghost p-1" :disabled="loading" @click="load">
          <RefreshCw class="w-3 h-3" :class="loading ? 'animate-spin' : ''" />
        </button>
      </div>
    </div>

    <div v-if="!fixedKind" class="flex items-center gap-1 flex-wrap">
      <button
        v-for="tab in tabs"
        :key="tab.id"
        type="button"
        class="h-7 px-2.5 rounded-full text-[11px] font-medium transition"
        :style="activeKind === tab.id ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 } : { color: 'var(--text-secondary)' }"
        @click="activeKind = tab.id"
      >
        {{ tab.label }}
      </button>
    </div>

    <div class="relative">
      <Search class="w-3.5 h-3.5 absolute left-2.5 top-1/2 -translate-y-1/2" style="color: var(--text-muted);" />
      <input v-model="query" :placeholder="t('vault.searchPlaceholder')" class="field-control w-full pl-8 pr-3 h-8 text-xs" />
    </div>

    <div v-if="loading" class="py-4 text-center text-[11px]" style="color: var(--text-muted);">...</div>
    <div v-else-if="filtered.length === 0" class="py-4 text-center text-[11px]" style="color: var(--text-muted);">
      {{ t('vault.preinstallEmpty') }}
    </div>
    <div v-else class="grid gap-1.5 overflow-y-auto pr-1" :class="[compact ? 'max-h-44 grid-cols-1' : 'max-h-52 grid-cols-2']">
      <button
        v-for="item in filtered"
        :key="keyOf(item.kind, item.fileName)"
        type="button"
        class="flex items-center gap-2.5 px-3 py-2 rounded-xl border text-left transition"
        :style="selectedKeys.has(keyOf(item.kind, item.fileName))
          ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
          : { borderColor: 'var(--border-subtle)', background: 'var(--bg-surface)' }"
        @click="toggleItem(item)"
      >
        <span
          class="w-4 h-4 rounded-md border flex items-center justify-center shrink-0"
          :style="selectedKeys.has(keyOf(item.kind, item.fileName))
            ? { borderColor: 'var(--accent)', background: 'var(--accent)', color: '#fff' }
            : { borderColor: 'var(--border-subtle)' }"
        >
          <Check v-if="selectedKeys.has(keyOf(item.kind, item.fileName))" class="w-3 h-3" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="text-xs font-medium truncate">{{ item.displayName || item.fileName }}</div>
          <div class="text-[10px] truncate flex items-center gap-1.5" style="color: var(--text-muted);">
            <span>{{ kindBadge(item.kind) }}</span>
            <span v-if="item.loader">· {{ item.loader }}</span>
            <span>· {{ bytes(item.sizeBytes) }}</span>
          </div>
        </div>
      </button>
    </div>
  </div>
</template>
