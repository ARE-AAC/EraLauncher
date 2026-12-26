<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { dlcApi } from '../api/packs'
import { computed, onMounted, ref } from 'vue'
import { Archive, RefreshCw, ShieldCheck, Layers } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bytes, type DlcItem, type DlcOverview } from '../api/packs'
import EraSelect from './EraSelect.vue'

const store = useAppStore()
const instance = computed(() => store.activeInstance)
const data = ref<DlcOverview>({ catalog:[], installed:[], worlds:[], vault:[] })
const busy = ref(false)
const selected = ref<Record<string,string>>({})
const confirm = ref<{item:DlcItem; disabling:boolean; worlds:string[]}>()
const error = ref('')
const locked = computed(() => busy.value || !!store.packProgress)
const installed = computed(() => new Map(data.value.installed.map(x => [x.item.id, x])))
const items = computed(() => {
  const all = new Map(data.value.catalog.map(x => [x.id, x]))
  for (const entry of data.value.installed) all.set(entry.item.id, entry.item)
  return [...all.values()]
})
const free = computed(() => {
  const taken = new Set(data.value.installed.flatMap(x => x.worlds))
  return data.value.worlds.filter(w => !taken.has(w))
})
const tiers = ['', '无损热插拔', '机制拓展', '世界拓展']
const colors = ['', '#059669', '#3b82f6', '#d97706']
async function run(action: 'list' | 'syncCatalog' | 'enable' | 'disable' | 'bindSave', dlcId?: string, worlds?: string[]) {
  if (!instance.value?.packId) return
  busy.value = true
  error.value = ''
  try {
    const before = dlcId ? installed.value.get(dlcId) : undefined
    data.value = await dlcApi[action]({
      instanceId: instance.value.id, dlcId, worlds, world: dlcId ? selected.value[dlcId] : undefined
    })
    confirm.value = undefined
    selected.value = {}
    if (action === 'enable' && before?.worlds.length) store.showNotice('已恢复世界：' + before.worlds.join('、'), 'success')
    else if (action === 'disable' && worlds?.length) store.showNotice('已移入保险库：' + worlds.join('、'), 'success')
    else if (action !== 'list') store.showNotice(action === 'syncCatalog' ? '已同步 DLC 目录' : 'DLC 状态已更新', 'success')
    if (action === 'enable' || action === 'disable') await store.reloadInstances()
  } catch (e) { error.value = errorMessage(e) }
  finally { busy.value = false }
}
function toggle(item: DlcItem) {
  const state = installed.value.get(item.id)
  error.value = ''
  if (item.tier === 3) {
    confirm.value = { item, disabling: !!state?.enabled, worlds: state?.enabled ? [...state.worlds] : [] }
  } else run(state?.enabled ? 'disable' : 'enable', item.id)
}
onMounted(async () => {
  await run('list')
  if (!error.value && instance.value?.dlcCatalogUrl && !items.value.length) await run('syncCatalog')
})
</script>

<template>
  <div class="space-y-4 text-xs">
    <section class="surface-card p-5 flex gap-3 items-center">
      <Layers class="w-5 h-5" style="color:var(--accent)"/>
      <div class="flex-1">
        <h3 class="font-bold text-sm">免费 DLC 拓展中心</h3>
        <p class="mt-1" style="color:var(--text-muted)">{{ !instance?.packId ? '请先订阅并同步本体。' : instance.dlcCatalogUrl ? '本体和拓展分开存放。切换前请先退出游戏。' : '当前版本未提供 DLC 目录。' }}</p>
      </div>
      <button class="btn-secondary px-4 py-2" :disabled="locked || !instance?.packId" @click="run('list')">刷新世界</button>
      <button class="btn-primary px-4 py-2 flex gap-2" :disabled="locked || !instance?.dlcCatalogUrl" @click="run('syncCatalog')"><RefreshCw class="w-4 h-4" :class="busy ? 'animate-spin':''"/>同步目录</button>
    </section>
    <p v-if="error" role="alert" class="text-rose-500">{{ error }}</p>
    <div class="grid grid-cols-2 gap-4">
      <article v-for="item in items" :key="item.id" class="surface-card p-5 space-y-3 min-w-0">
        <div class="flex items-center gap-2">
          <span class="tag-badge" :style="{ color:colors[item.tier] }">Tier {{ item.tier }} · {{ tiers[item.tier] }}</span>
          <span class="tag-badge">{{ bytes(item.sizeBytes) }}</span>
          <span class="ml-auto font-semibold" style="color:var(--accent)">{{ installed.get(item.id)?.enabled ? '已启用' : installed.has(item.id) ? '已停用' : '未安装' }}</span>
        </div>
        <h3 class="font-bold text-base truncate">{{ item.name }} <small class="font-normal opacity-60">v{{ item.version }}</small></h3>
        <p class="leading-5 break-words" style="color:var(--text-secondary)">{{ item.summary }}</p>
        <div class="flex flex-wrap gap-1">
          <span v-for="tag in item.tags" :key="tag" class="tag-badge">{{ tag }}</span>
          <span v-if="item.requiresPackMinVersion" class="tag-badge">本体 ≥ {{ item.requiresPackMinVersion }}</span>
          <span v-if="item.conflictsWith?.length" class="tag-badge">冲突：{{ item.conflictsWith.join('、') }}</span>
        </div>
        <template v-if="item.tier === 3 && installed.get(item.id)?.enabled">
          <p>已绑定：{{ installed.get(item.id)?.worlds.join('、') || '暂无，请在创建世界后绑定' }}</p>
          <div v-if="free.length" class="flex gap-2">
            <EraSelect v-model="selected[item.id]" :groups="[{options:free.map(w=>({value:w,label:w}))}]" placeholder="选择现有世界" width-class="flex-1 min-w-0"/>
            <button :disabled="locked || !selected[item.id]" @click="run('bindSave', item.id)" class="btn-secondary px-4">绑定世界</button>
          </div>
        </template>
        <div class="flex items-center gap-3">
          <p class="flex-1 leading-5" style="color:var(--text-muted)">{{ item.tier === 3 ? '停用时将绑定世界移入保险库' : item.tier === 2 ? '切换前自动备份受影响目录' : '按挂载记录精确卸载' }}</p>
          <button class="px-5 py-2" :class="installed.get(item.id)?.enabled ? 'btn-secondary':'btn-primary'" :disabled="locked" @click="toggle(item)">
            {{ installed.get(item.id)?.enabled ? '停用' : installed.has(item.id) ? '重新启用' : '安装并启用' }}
          </button>
        </div>
      </article>
    </div>
    <section class="surface-card p-5 space-y-3">
      <h3 class="font-bold text-sm flex items-center gap-2"><Archive class="w-4 h-4"/>世界保险库 · {{ data.vault.length }}</h3>
      <p v-if="!data.vault.length" style="color:var(--text-muted)">目前没有隔离的世界。重新启用所需 DLC 后，世界会自动归位。</p>
      <div v-for="world in data.vault" :key="world" class="flex items-center gap-3">
        <ShieldCheck class="w-4 h-4 text-emerald-500"/><span class="flex-1">{{ world.split('/')[1] }}</span>
        <span class="tag-badge">需要 {{ installed.get(world.split('/')[0])?.item.name }}</span>
      </div>
    </section>
    <Teleport to="body">
      <div v-if="confirm" class="fixed inset-0 z-[90] flex items-center justify-center bg-black/40 backdrop-blur-sm">
        <section class="popover-panel p-6 w-[510px] text-xs max-h-[80vh] overflow-auto space-y-4" role="dialog" aria-modal="true" style="color:var(--text-primary)">
          <h3 class="font-bold text-base">{{ confirm.disabling ? '确认停用并隔离世界' : '启用世界拓展' }} · {{ confirm.item.name }}</h3>
          <template v-if="confirm.disabling">
            <p>以下已绑定世界会移出 saves，重新启用此 DLC 后恢复。请核对是否遗漏依赖此 DLC 的世界。</p>
            <p class="rounded-xl p-3 text-amber-600" style="background:var(--bg-subtle)">{{ confirm.worlds.join('、') || '尚未绑定世界，停用不会保护任何存档。' }}</p>
          </template>
          <template v-else>
            <p v-if="installed.get(confirm.item.id)?.worlds.length">自动恢复：{{ installed.get(confirm.item.id)?.worlds.join('、') }}</p>
            <p>可勾选要绑定的世界；只用于新世界时，请在创建后返回绑定。</p>
            <label v-for="w in free" :key="w" class="flex gap-2 items-center"><input type="checkbox" :value="w" v-model="confirm.worlds" style="accent-color:var(--accent)"/>{{ w }}</label>
          </template>
          <p v-if="error" class="text-rose-500">{{ error }}</p>
          <div class="flex justify-end gap-2">
            <button class="btn-secondary px-4 py-2" :disabled="locked" @click="confirm = undefined">返回</button>
            <button class="btn-primary px-4 py-2" :disabled="locked" @click="run(confirm.disabling ? 'disable' : 'enable', confirm.item.id, confirm.worlds)">
              {{ confirm.disabling ? '确认停用' : '确认启用' }}
            </button>
          </div>
        </section>
      </div>
    </Teleport>
  </div>
</template>
