<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { X, Package, Sparkles, Image, Globe, Search, Trash2, Power, FolderOpen, RefreshCw, Info, Archive } from 'lucide-vue-next'
import { errorMessage } from '../api/bridge'
import { instancesApi } from '../api/instances'
import { vaultApi } from '../api/vault'
import { bytes } from '../api/packs'
import type { ContentKind, InstalledModDetail, InstanceContentItem, VaultDeployRef, VaultKind } from '../api/contracts'
import type { EraInstance } from '../stores/models'
import { useAppStore } from '../stores/appStore'
import { t } from '../i18n'
import ModDetailDrawer from './ModDetailDrawer.vue'
import VaultPickerSection from './vault/VaultPickerSection.vue'

const props = defineProps<{ instance: EraInstance }>()
const emit = defineEmits<{ close: [] }>()
const store = useAppStore()

const tabs = computed<{ kind: ContentKind; label: string }[]>(() => [
  { kind: 'mod', label: t('vault.kindMod') },
  { kind: 'shader', label: t('vault.kindShader') },
  { kind: 'resourcepack', label: t('vault.kindResourcePack') },
  { kind: 'world', label: t('audit.world') }
])
const activeKind = ref<ContentKind>('mod')
const query = ref('')
const items = ref<InstanceContentItem[]>([])
const loading = ref(false)
const busyName = ref('')
const confirmDeleteName = ref('')
const error = ref('')
const selectedModName = ref('')
const modDetail = ref<InstalledModDetail | null>(null)
const detailLoading = ref(false)
const detailError = ref('')
const showVaultAdd = ref(false)
const vaultSelected = ref<VaultDeployRef[]>([])
const addingFromVault = ref(false)
let detailTicket = 0

const vaultKindForTab = computed<VaultKind>(() => (activeKind.value === 'world' ? 'map' : activeKind.value))

const filtered = computed(() => {
  const q = query.value.trim().toLowerCase()
  if (!q) return items.value
  return items.value.filter((i) => i.name.toLowerCase().includes(q))
})

const totalBytes = computed(() => items.value.reduce((acc, i) => acc + i.sizeBytes, 0))

let revision = 0
async function load() {
  const ticket = ++revision
  loading.value = true
  error.value = ''
  confirmDeleteName.value = ''
  try {
    const next = await instancesApi.contentList({ instanceId: props.instance.id, kind: activeKind.value })
    if (ticket === revision) items.value = next
  } catch (e) {
    if (ticket === revision) error.value = errorMessage(e) || t('audit.loadError')
  } finally {
    if (ticket === revision) loading.value = false
  }
}

let tab = 0
watch([activeKind, () => props.instance.id], () => {
  ++tab
  items.value = []
  showVaultAdd.value = false
  query.value = ''
  vaultSelected.value = []
  closeModDetail()
  void load()
})

async function applyVaultSelection() {
  if (vaultSelected.value.length === 0 || addingFromVault.value || busyName.value) return
  const expected = tab
  addingFromVault.value = true
  error.value = ''
  try {
    const report = await vaultApi.installToInstance({ instanceId: props.instance.id, items: vaultSelected.value.slice() })
    if (expected !== tab) { await store.reloadInstances(); return }
    vaultSelected.value = []
    showVaultAdd.value = false
    await Promise.all([load(), store.reloadInstances()])
    if (expected !== tab) return
    if (report.errors.length > 0) error.value = report.errors[0]
    else store.showNotice(t('audit.deploy', { count: report.installedCount, skipped: report.skippedCount }), 'success')
  } catch (e) {
    if (expected === tab) error.value = errorMessage(e) || t('audit.installError')
  } finally {
    addingFromVault.value = false
  }
}

function closeModDetail() {
  ++detailTicket
  selectedModName.value = ''
  modDetail.value = null
  detailError.value = ''
  detailLoading.value = false
}

async function openModDetail(item: InstanceContentItem) {
  if (item.kind !== 'mod') return
  const ticket = ++detailTicket
  selectedModName.value = item.name
  modDetail.value = null
  detailError.value = ''
  detailLoading.value = true
  try {
    const res = await instancesApi.inspectMod({ instanceId: props.instance.id, name: item.name })
    if (ticket !== detailTicket) return
    modDetail.value = res
  } catch (e) {
    if (ticket !== detailTicket) return
    detailError.value = errorMessage(e) || t('audit.modRead')
  } finally {
    if (ticket === detailTicket) detailLoading.value = false
  }
}

async function toggleSelectedMod() {
  const cur = modDetail.value
  if (!cur) return
  const targetItem = items.value.find((i) => i.name === cur.fileName)
  if (!targetItem) return
  const expected = tab
  await toggleMod(targetItem)
  if (expected !== tab) return
  const nextName = cur.enabled ? `${cur.fileName}.disabled` : cur.fileName.replace(/\.disabled$/i, '')
  const nextItem = items.value.find((i) => i.name === nextName)
  if (nextItem) await openModDetail(nextItem)
}

onMounted(() => {
  void load()
})

async function toggleMod(item: InstanceContentItem) {
  if (busyName.value || addingFromVault.value) return
  const expected = tab
  busyName.value = item.name
  error.value = ''
  try {
    const next = await instancesApi.contentToggle({
      instanceId: props.instance.id,
      kind: 'mod',
      name: item.name,
      enabled: !item.enabled
    })
    if (expected !== tab) return
    store.showNotice(`${next.enabled ? t('audit.on') : t('audit.off')} ${next.name}`, 'info')
    await Promise.all([load(), store.reloadInstances()])
  } catch (e) {
    if (expected !== tab) return
    error.value = errorMessage(e) || t('audit.toggleFail')
  } finally {
    busyName.value = ''
  }
}

async function deleteItem(item: InstanceContentItem) {
  if (busyName.value || addingFromVault.value) return
  const expected = tab
  busyName.value = item.name
  error.value = ''
  try {
    const res = await instancesApi.contentDelete({
      instanceId: props.instance.id,
      kind: item.kind,
      name: item.name
    })
    if (expected !== tab) return
    confirmDeleteName.value = ''
    store.showNotice(t('audit.removed', { name: item.name, size: bytes(res.freedBytes) }), 'success')
    await Promise.all([load(), store.reloadInstances()])
  } catch (e) {
    if (expected !== tab) return
    error.value = errorMessage(e) || t('audit.removeFail')
  } finally {
    busyName.value = ''
  }
}

async function openInstanceFolder() {
  await instancesApi.openFolder({
    id: props.instance.id,
    folder: activeKind.value === 'world' ? 'saves' : undefined
  }).catch(() => {})
}
</script>

<template>
  <Teleport to="body">
    <div class="fixed inset-0 z-[92] bg-black/40 backdrop-blur-sm flex items-center justify-center p-6" @click.self="emit('close')">
      <section role="dialog" aria-modal="true" :aria-label="t('audit.content')" class="popover-panel w-[760px] h-[80vh] flex flex-col p-6 gap-4 text-xs" style="color:var(--text-primary)">
        <div class="flex items-center gap-3">
          <div class="w-10 h-10 rounded-2xl flex items-center justify-center shrink-0" style="background:var(--bg-active); color:var(--accent)">
            <Package class="w-5 h-5" />
          </div>
          <div class="flex-1 min-w-0">
            <h3 class="text-base font-bold truncate">{{ instance.name }} · {{ t('audit.content') }}</h3>
            <p class="mt-0.5 text-[11px]" style="color:var(--text-muted)">
              {{ t('audit.stats', { count: items.length, size: bytes(totalBytes) }) }}
            </p>
          </div>
          <button class="btn-primary px-3 py-1.5 text-[11px] flex items-center gap-1" :disabled="addingFromVault" @click="showVaultAdd = !showVaultAdd; vaultSelected = []">
            <Archive class="w-3.5 h-3.5" /> {{ t('vault.addFromVault') }}
          </button>
          <button class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1" @click="openInstanceFolder">
            <FolderOpen class="w-3.5 h-3.5" /> {{ t('audit.folder') }}
          </button>
          <button class="btn-ghost p-2" :aria-label="t('topbar.close')" @click="emit('close')"><X class="w-4 h-4" /></button>
        </div>

        <div class="flex items-center justify-between gap-3 flex-wrap">
          <nav class="inline-flex items-center gap-1 p-1 rounded-full border" style="background:var(--bg-subtle); border-color:var(--border-subtle)">
            <button
              v-for="tab in tabs"
              :key="tab.kind"
              class="h-8 px-3.5 rounded-full text-xs font-medium transition flex items-center gap-1.5"
              :style="activeKind === tab.kind ? { background:'var(--bg-surface)', color:'var(--accent)', fontWeight:600 } : { color:'var(--text-secondary)' }"
              @click="activeKind = tab.kind"
            >
              <Package v-if="tab.kind === 'mod'" class="w-3.5 h-3.5" />
              <Sparkles v-else-if="tab.kind === 'shader'" class="w-3.5 h-3.5" />
              <Image v-else-if="tab.kind === 'resourcepack'" class="w-3.5 h-3.5" />
              <Globe v-else class="w-3.5 h-3.5" />
              <span>{{ tab.label }}</span>
            </button>
          </nav>

          <div class="flex items-center gap-2 flex-1 min-w-[200px] max-w-[280px]">
            <div class="relative flex-1">
              <Search class="w-3.5 h-3.5 absolute left-3 top-1/2 -translate-y-1/2" style="color:var(--text-muted)" />
              <input v-model="query" :placeholder="t('audit.filter')" class="field-control w-full pl-8 pr-3 h-9 text-xs" />
            </div>
            <button class="btn-secondary p-2" :disabled="loading" :title="t('common.refresh')" @click="load">
              <RefreshCw class="w-3.5 h-3.5" :class="loading ? 'animate-spin' : ''" />
            </button>
          </div>
        </div>

        <p v-if="error" role="alert" class="text-rose-500">{{ error }}</p>

        <div v-if="showVaultAdd" :inert="addingFromVault" class="space-y-2">
          <VaultPickerSection v-model="vaultSelected" :fixed-kind="vaultKindForTab" compact />
          <div class="flex justify-end gap-2">
            <button class="btn-secondary px-3 py-1.5 text-[11px]" @click="showVaultAdd = false; vaultSelected = []">{{ t('common.cancel') }}</button>
            <button class="btn-primary px-3.5 py-1.5 text-[11px]" :disabled="vaultSelected.length === 0 || addingFromVault" @click="applyVaultSelection">
              {{ addingFromVault ? t('audit.working') : t('vault.deploySelected', { count: vaultSelected.length }) }}
            </button>
          </div>
        </div>

        <ModDetailDrawer
          v-if="selectedModName"
          :detail="modDetail"
          :loading="detailLoading"
          :busy="busyName === (modDetail?.fileName ?? selectedModName)"
          :error="detailError"
          @back="closeModDetail"
          @toggle="toggleSelectedMod"
          @open-link="emit('close')"
        />

        <div v-else class="flex-1 overflow-y-auto space-y-2 pr-1">
          <div v-if="loading" class="p-10 text-center" style="color:var(--text-muted)">{{ t('audit.scanning') }}</div>
          <div v-else-if="filtered.length === 0" class="p-10 text-center rounded-2xl" style="background:var(--bg-subtle); color:var(--text-muted)">
            {{ query ? t('audit.none') : t('audit.empty') }}
          </div>
          <div
            v-for="item in filtered"
            :key="item.name"
            class="flex items-center justify-between gap-3 px-4 py-2.5 rounded-2xl border transition"
            style="background:var(--bg-subtle); border-color:var(--border-subtle)"
            :class="[!item.enabled ? 'opacity-65' : '', item.kind === 'mod' ? 'cursor-pointer hover:border-[var(--accent)]' : '']"
            @click="item.kind === 'mod' && openModDetail(item)"
          >
            <div class="min-w-0 flex-1">
              <div class="font-medium text-xs truncate font-mono" :title="item.name">{{ item.name }}</div>
              <div class="text-[11px] mt-0.5 flex items-center gap-2" style="color:var(--text-muted)">
                <span>{{ bytes(item.sizeBytes) }}</span>
                <span v-if="item.kind === 'mod'" class="tag-badge text-[10px]" :style="item.enabled ? { color:'var(--accent)', background:'var(--bg-active)' } : {}">
                  {{ item.enabled ? t('audit.on') : t('audit.off') }}
                </span>
                <span v-else-if="item.isDirectory" class="tag-badge text-[10px]">{{ t('audit.dir') }}</span>
              </div>
            </div>

            <div class="flex items-center gap-1.5 shrink-0" @click.stop>
              <button
                v-if="item.kind === 'mod'"
                class="btn-secondary px-2.5 py-1.5 text-[11px] flex items-center gap-1"
                :title="t('audit.detail')"
                @click="openModDetail(item)"
              >
                <Info class="w-3 h-3" />
                <span>{{ t('audit.detail') }}</span>
              </button>
              <button
                v-if="item.kind === 'mod'"
                class="btn-secondary px-2.5 py-1.5 text-[11px] flex items-center gap-1"
                :disabled="busyName === item.name"
                @click="toggleMod(item)"
              >
                <Power class="w-3 h-3" />
                <span>{{ item.enabled ? t('audit.disable') : t('audit.enable') }}</span>
              </button>

              <template v-if="confirmDeleteName === item.name">
                <button
                  class="px-3 py-1.5 rounded-full text-[11px] font-semibold bg-rose-500 text-white hover:bg-rose-600 transition"
                  :disabled="busyName === item.name"
                  @click="deleteItem(item)"
                >
                  {{ busyName === item.name ? t('audit.deleting') : item.kind === 'world' ? t('audit.delSave') : t('audit.confirm') }}
                </button>
                <button class="btn-ghost px-2 py-1.5 text-[11px]" @click="confirmDeleteName = ''">{{ t('common.cancel') }}</button>
              </template>
              <button
                v-else
                class="btn-ghost p-1.5 text-rose-500"
                :disabled="busyName === item.name"
                :title="t('audit.delete')"
                @click="confirmDeleteName = item.name"
              >
                <Trash2 class="w-3.5 h-3.5" />
              </button>
            </div>
          </div>
        </div>
      </section>
    </div>
  </Teleport>
</template>
