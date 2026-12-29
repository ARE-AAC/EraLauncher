<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Archive, Upload, FolderOpen, Search, RefreshCw, Download, Trash2, Check, PackagePlus } from 'lucide-vue-next'
import { errorMessage } from '../../api/bridge'
import { vaultApi } from '../../api/vault'
import { bytes } from '../../api/packs'
import type { VaultDeployRef, VaultItem, VaultKind, VaultSummary } from '../../api/contracts'
import { useAppStore } from '../../stores/appStore'
import EraSelect from '../EraSelect.vue'
import { t } from '../../i18n'

const store = useAppStore()
const items = ref<VaultItem[]>([])
const summary = ref<VaultSummary>({ totalCount: 0, totalBytes: 0, counts: {} })
const activeKind = ref<VaultKind | 'all'>('all')
const query = ref('')
const loading = ref(false)
const busy = ref(false)
const selected = ref<Set<string>>(new Set())
const targetInstanceId = ref(store.activeInstance?.id ?? '')
const confirmDeleteKey = ref('')

const tabs = computed<{ id: VaultKind | 'all'; label: string; count: number }[]>(() => [
  { id: 'all', label: t('vault.all'), count: summary.value.totalCount },
  { id: 'mod', label: t('vault.kindMod'), count: summary.value.counts.mod ?? 0 },
  { id: 'shader', label: t('vault.kindShader'), count: summary.value.counts.shader ?? 0 },
  { id: 'resourcepack', label: t('vault.kindResourcePack'), count: summary.value.counts.resourcepack ?? 0 },
  { id: 'datapack', label: t('vault.kindDataPack'), count: summary.value.counts.datapack ?? 0 },
  { id: 'map', label: t('vault.kindMap'), count: summary.value.counts.map ?? 0 },
  { id: 'modpack', label: t('vault.kindModpack'), count: summary.value.counts.modpack ?? 0 }
])

const instanceGroups = computed(() => [
  {
    options: store.instances.map((i) => ({ value: i.id, label: `${i.name} · MC ${i.mcVersion}` }))
  }
])

const filtered = computed(() => {
  const q = query.value.trim().toLowerCase()
  return items.value.filter((i) => {
    if (activeKind.value !== 'all' && i.kind !== activeKind.value) return false
    if (!q) return true
    return (
      i.fileName.toLowerCase().includes(q)
      || i.displayName.toLowerCase().includes(q)
      || (i.loader ?? '').toLowerCase().includes(q)
      || (i.mcVersion ?? '').toLowerCase().includes(q)
    )
  })
})

function keyOf(item: Pick<VaultItem, 'kind' | 'fileName'>): string {
  return `${item.kind}/${item.fileName}`
}

function kindLabel(kind: VaultKind): string {
  if (kind === 'mod') return t('vault.kindMod')
  if (kind === 'shader') return t('vault.kindShader')
  if (kind === 'resourcepack') return t('vault.kindResourcePack')
  if (kind === 'datapack') return t('vault.kindDataPack')
  if (kind === 'map') return t('vault.kindMap')
  return t('vault.kindModpack')
}

function toggleSelect(item: VaultItem) {
  if (busy.value || item.kind === 'modpack' || item.kind === 'datapack') return
  const next = new Set(selected.value)
  const k = keyOf(item)
  if (next.has(k)) next.delete(k)
  else next.add(k)
  selected.value = next
}

let revision = 0
async function load() {
  const ticket = ++revision
  loading.value = true
  try {
    const [list, sum] = await Promise.all([vaultApi.list({ kind: 'all' }), vaultApi.summary()])
    if (revision !== ticket) return
    items.value = list
    summary.value = sum
    if (!targetInstanceId.value && store.activeInstance?.id) targetInstanceId.value = store.activeInstance.id
    const valid = new Set(list.map(keyOf))
    selected.value = new Set(Array.from(selected.value).filter((k) => valid.has(k)))
  } catch (e) {
    if (revision === ticket) store.showNotice(errorMessage(e) || t('audit.loadError'), 'error')
  } finally {
    if (ticket === revision) loading.value = false
  }
}

async function importLocal() {
  if (busy.value) return
  busy.value = true
  try {
    const hint = activeKind.value === 'all' ? undefined : activeKind.value
    const added = await vaultApi.importLocal({ kind: hint })
    if (added.length > 0) {
      store.showNotice(t('audit.add', { count: added.length }), 'success')
      await load()
    }
  } catch (e) {
    store.showNotice(errorMessage(e) || t('audit.importFail'), 'error')
  } finally {
    busy.value = false
  }
}

async function deployItems(refs: VaultDeployRef[]) {
  if (busy.value) return
  const targetId = targetInstanceId.value
  if (!targetId) {
    store.showNotice(t('audit.choose'), 'error')
    return
  }
  if (refs.length === 0) return
  busy.value = true
  try {
    const report = await vaultApi.installToInstance({ instanceId: targetId, items: refs })
    await store.reloadInstances()
    if (targetInstanceId.value !== targetId) return
    const stats = { count: report.installedCount, skipped: report.skippedCount }
    if (report.errors.length > 0) {
      store.showNotice(t('audit.deploy', stats) + ' · ' + report.errors[0], 'error')
    } else {
      store.showNotice(t('audit.deploy', stats), 'success')
      selected.value = new Set()
    }
  } catch (e) {
    store.showNotice(errorMessage(e) || t('audit.installError'), 'error')
  } finally {
    busy.value = false
  }
}

async function deploySelected() {
  const refs: VaultDeployRef[] = []
  for (const item of items.value) {
    if (selected.value.has(keyOf(item)) && item.kind !== 'modpack' && item.kind !== 'datapack') {
      refs.push({ kind: item.kind, fileName: item.fileName })
    }
  }
  await deployItems(refs)
}

async function importModpack(item: VaultItem) {
  if (busy.value) return
  busy.value = true
  try {
    const previous = store.activeInstance?.id
    const res = await vaultApi.installModpack({ fileName: item.fileName, customName: item.displayName || undefined })
    await store.reloadInstances()
    if (store.activeInstance?.id === previous) await store.setActiveInstance(res.instance.id)
    store.showNotice(t('audit.pack', { name: res.instance.name }), 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || t('audit.importFail'), 'error')
  } finally {
    busy.value = false
    store.taskProgress = null
  }
}

async function removeItem(item: VaultItem) {
  if (busy.value) return
  busy.value = true
  try {
    const res = await vaultApi.delete({ kind: item.kind, fileName: item.fileName })
    confirmDeleteKey.value = ''
    store.showNotice(t('audit.removed', { name: item.fileName, size: bytes(res.freedBytes) }), 'success')
    await load()
  } catch (e) {
    store.showNotice(errorMessage(e) || t('audit.removeFail'), 'error')
  } finally {
    busy.value = false
  }
}

async function openVaultFolder() {
  await vaultApi.openFolder({ kind: activeKind.value }).catch(() => {})
}

watch(() => store.vaultRevision, () => { void load() })
onMounted(() => { void load() })
</script>

<template>
  <div class="space-y-4">
    <div class="flex items-center justify-between flex-wrap gap-3">
      <div>
        <h2 class="text-lg font-bold flex items-center gap-2">
          <Archive class="w-4 h-4" style="color: var(--accent);" />
          <span>{{ t('vault.title') }}</span>
          <span class="tag-badge text-[11px]" style="color: var(--accent); background: var(--bg-active);">
            {{ summary.totalCount }} · {{ bytes(summary.totalBytes) }}
          </span>
        </h2>
        <p class="text-xs mt-0.5" style="color: var(--text-muted);">{{ t('vault.subtitle') }}</p>
      </div>
      <div class="flex items-center gap-2">
        <button class="btn-secondary px-3.5 py-2 text-xs flex items-center gap-1.5" @click="openVaultFolder">
          <FolderOpen class="w-3.5 h-3.5" /> {{ t('vault.openFolder') }}
        </button>
        <button class="btn-primary px-3.5 py-2 text-xs flex items-center gap-1.5" :disabled="busy" @click="importLocal">
          <Upload class="w-3.5 h-3.5" /> {{ t('vault.importLocal') }}
        </button>
      </div>
    </div>

    <div class="flex items-center justify-between flex-wrap gap-3">
      <div class="inline-flex flex-wrap items-center gap-1 p-1 rounded-full border" style="background: var(--bg-surface); border-color: var(--border-subtle);">
        <button
          v-for="tab in tabs"
          :key="tab.id"
          class="h-8 px-3 rounded-full text-xs font-medium flex items-center gap-1.5 transition"
          :style="activeKind === tab.id ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 } : { color: 'var(--text-secondary)' }"
          @click="activeKind = tab.id"
        >
          <span>{{ tab.label }}</span>
          <span v-if="tab.count > 0" class="text-[10px] px-1.5 py-0.2 rounded-full opacity-80" style="background: var(--bg-subtle);">{{ tab.count }}</span>
        </button>
      </div>

      <div class="flex items-center gap-2 flex-wrap">
        <div class="relative w-56">
          <Search class="w-3.5 h-3.5 absolute left-3 top-1/2 -translate-y-1/2" style="color: var(--text-muted);" />
          <input v-model="query" :placeholder="t('vault.searchPlaceholder')" class="field-control w-full pl-8 pr-3 h-9 text-xs" />
        </div>
        <EraSelect
          v-if="store.instances.length > 0"
          :model-value="targetInstanceId"
          width-class="w-52"
          pill
          :placeholder="t('vault.selectTargetInstance')"
          :groups="instanceGroups"
          @update:model-value="!busy && (targetInstanceId = $event)"
        />
        <button
          v-if="selected.size > 0"
          class="btn-primary px-3.5 h-9 text-xs flex items-center gap-1.5"
          :disabled="busy"
          @click="deploySelected"
        >
          <Download class="w-3.5 h-3.5" /> {{ t('vault.deploySelected', { count: selected.size }) }}
        </button>
        <button class="btn-secondary p-2 h-9 w-9 flex items-center justify-center" :disabled="loading" @click="load">
          <RefreshCw class="w-3.5 h-3.5" :class="loading ? 'animate-spin' : ''" />
        </button>
      </div>
    </div>

    <div v-if="loading && items.length === 0" class="surface-card p-10 text-center text-xs" style="color: var(--text-muted);">...</div>
    <div v-else-if="filtered.length === 0" class="surface-card p-12 text-center space-y-2">
      <Archive class="w-8 h-8 mx-auto opacity-45" />
      <div class="text-xs" style="color: var(--text-muted);">{{ t('vault.empty') }}</div>
    </div>
    <div v-else class="grid grid-cols-2 gap-3">
      <div
        v-for="item in filtered"
        :key="keyOf(item)"
        class="surface-card p-4 flex items-center justify-between gap-3 transition"
        :style="selected.has(keyOf(item)) ? { borderColor: 'var(--accent)', boxShadow: '0 0 0 1px var(--accent-soft)' } : {}"
      >
        <div class="flex items-center gap-3 min-w-0 flex-1">
          <button
            v-if="item.kind !== 'modpack' && item.kind !== 'datapack'"
            type="button"
            class="w-4 h-4 rounded-md border flex items-center justify-center shrink-0"
            :style="selected.has(keyOf(item)) ? { borderColor: 'var(--accent)', background: 'var(--accent)', color: '#fff' } : { borderColor: 'var(--border-subtle)' }"
            @click="toggleSelect(item)"
          >
            <Check v-if="selected.has(keyOf(item))" class="w-3 h-3" />
          </button>
          <div class="min-w-0 flex-1">
            <div class="flex items-center gap-2">
              <span class="font-semibold text-xs truncate" :title="item.displayName">{{ item.displayName || item.fileName }}</span>
              <span class="tag-badge text-[10px] shrink-0" style="color: var(--accent); background: var(--bg-active);">{{ kindLabel(item.kind) }}</span>
              <span v-if="item.loader" class="tag-badge text-[10px] shrink-0">{{ item.loader }}</span>
            </div>
            <div class="text-[11px] font-mono truncate mt-0.5" style="color: var(--text-muted);" :title="item.fileName">{{ item.fileName }}</div>
            <div class="text-[10px] mt-0.5 flex items-center gap-2" style="color: var(--text-muted);">
              <span>{{ bytes(item.sizeBytes) }}</span>
              <span v-if="item.version">v{{ item.version }}</span>
              <span v-if="item.mcVersion">MC {{ item.mcVersion }}</span>
              <span v-if="item.hasChineseLang" class="text-emerald-500">{{ t('audit.chinese') }}</span>
            </div>
          </div>
        </div>

        <div class="flex items-center gap-1.5 shrink-0">
          <button
            v-if="item.kind === 'modpack'"
            class="btn-primary px-3 py-1.5 text-[11px] flex items-center gap-1"
            :disabled="busy"
            @click="importModpack(item)"
          >
            <PackagePlus class="w-3 h-3" /> {{ t('vault.importAsInstance') }}
          </button>
          <span v-else-if="item.kind === 'datapack'" class="text-xs max-w-48">{{ t('audit.data') }}</span>
          <button
            v-else
            class="btn-primary px-3 py-1.5 text-[11px] flex items-center gap-1"
            :disabled="busy"
            @click="deployItems([{ kind: item.kind, fileName: item.fileName }])"
          >
            <Download class="w-3 h-3" /> {{ t('vault.deployOne') }}
          </button>
          <template v-if="confirmDeleteKey === keyOf(item)">
            <button class="px-2.5 py-1.5 rounded-full text-[11px] font-semibold bg-rose-500 text-white" :disabled="busy" @click="removeItem(item)">
              {{ t('vault.confirmDelete') }}
            </button>
            <button class="btn-ghost px-2 py-1.5 text-[11px]" @click="confirmDeleteKey = ''">{{ t('common.cancel') }}</button>
          </template>
          <button v-else class="btn-ghost p-1.5 text-rose-500" :disabled="busy" @click="confirmDeleteKey = keyOf(item)">
            <Trash2 class="w-3.5 h-3.5" />
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
