<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { shadersApi } from '../api/localization'
import { computed, ref, watch } from 'vue'
import { ChevronRight, Languages, RefreshCw, RotateCcw, Save, Search, SlidersHorizontal } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { translate } from '../api/localization'
import EraSelect from '../components/EraSelect.vue'
import ModLocalization from '../components/ModLocalization.vue'

import type { Labels, Option, Inspection } from '../api/contracts'
const store = useAppStore()
const instanceId = computed(() => store.activeInstance?.id)
const packs = ref<string[]>([])
const active = ref('')
const current = ref<Inspection>()
const pack = computed(() => current.value?.pack)
const selection = ref('')
const screen = ref('')
const query = ref('')
const changes = ref<Labels>({})
const dirty = computed(() => Object.keys(changes.value).length)
const pending = ref(false)
let generation = 0
const status = computed(() => {
  const info = current.value
  if (!info) return ''
  if (info.synced && info.inUse) return '已永久汉化 · 游戏当前正在使用此光影'
  if (info.synced) return '已永久汉化 · 独立副本已保留（当前游戏正使用其他光影，可随时切换）'
  return info.hasCopy ? '原包或副本已变更 · 请重新同步' : '尚未同步至游戏'
})
const confirmReset = ref(false)
const summary = ref('')
const chosenProfile = ref('')
const shaderTargetLang = ref<'zh_cn' | 'zh_tw' | 'en_us'>('zh_cn')
const busy = computed(() => pending.value || !!store.localizationProgress)

function label(key: string, alt = '') {
  return pack.value?.chinese[key] || pack.value?.english[key] || alt
}
function original(opt: Option) {
  return current.value?.overrides[opt.key] ?? opt.defaultValue
}
function value(opt: Option) { return changes.value[opt.key] ?? original(opt) }
function valueLabel(opt: Option, v: string) { return label('value.' + opt.key + '.' + v, v) }
function change(opt: Option, next: string) {
  if (busy.value) return
  chosenProfile.value = ''
  if (next === original(opt)) delete changes.value[opt.key]
  else changes.value[opt.key] = next
}
const index = computed(() => new Map(pack.value?.options.map(o => [o.key, o])))
const presets = computed(() => Object.entries(pack.value?.profiles || {}).filter(([, v]) => Object.keys(v).length))
const matching = computed(() => chosenProfile.value || presets.value.find(([, values]) =>
  Object.entries(values).every(([k, v]) => index.value.has(k) && value(index.value.get(k)!) === v))?.[0])
function profile(id: string, values: Labels) {
  if (busy.value) return
  for (const [k, v] of Object.entries(values)) {
    const opt = index.value.get(k)
    if (opt) change(opt, v)
  }
  chosenProfile.value = id
}
const language = computed(() => {
  if (!pack.value) return ''
  const keys = new Set([...Object.keys(pack.value.english), ...pack.value.options.map(o => 'option.' + o.key)])
  return [...keys].filter(k => pack.value?.chinese[k]).length + ' / ' + keys.size
})
const child = (item: string) => item.startsWith('[') && item.endsWith(']') ? item.slice(1, -1) : null
const screens = computed(() => {
  const byName = new Map(pack.value?.screens.map(s => [s.name, s]))
  const ordered: { id: string; depth: number }[] = []
  function add(id: string, depth: number) {
    const menu = byName.get(id)
    if (!menu || depth > 32) return
    byName.delete(id)
    ordered.push({ id, depth })
    for (const token of menu.items) {
      const next = child(token)
      if (next) add(next, depth + 1)
    }
  }
  add('', 0)
  for (const key of byName.keys()) add(key, 1)
  return ordered
})
function navigate(id: string) {
  query.value = ''
  screen.value = id
}
const menu = computed(() => pack.value?.screens.find(s => s.name === screen.value))
const slots = computed(() => {
  const p = pack.value
  if (!p) return []
  const q = query.value.trim().toLowerCase()
  if (q || !menu.value) return p.options.filter(o => [o.key, label('option.' + o.key), label('option.' + o.key + '.comment'),
    p.english['option.' + o.key]].some(s => s?.toLowerCase().includes(q))).map(o => o.key)
  const explicit = new Set(p.screens.flatMap(s => s.items))
  return menu.value.items.flatMap(token => {
    if (token === '*') return p.options.filter(o => !explicit.has(o.key)).map(o => o.key)
    if (token === '<empty>' || index.value.has(token) || child(token)) return [token]
    return [] // <profile> lives in the sticky workbench toolbar
  })
})
const controls = computed(() => slots.value.map(key => ({ key, option: index.value.get(key), child: child(key) })))
const columns = computed(() => Math.min(query.value ? 2 : menu.value?.columns || 2, 3))
function apply(data: Inspection) {
  current.value = data
  changes.value = {}
  chosenProfile.value = ''
  confirmReset.value = false
}
async function perform(action: () => Promise<void>) {
  const ticket = ++generation
  pending.value = true
  try { await action() } catch (e) {
    if (ticket === generation) store.showNotice(errorMessage(e), 'error')
  } finally { if (ticket === generation) pending.value = false }
}
async function inspect(name: string) {
  const id = instanceId.value
  if (!id) return
  const ticket = generation
  const data = await shadersApi.inspect({ instanceId: id, name })
  if (ticket !== generation || id !== instanceId.value) return
  selection.value = name
  summary.value = ''
  navigate('')
  apply(data)
}
function load() {
  generation++
  pending.value = false
  active.value = ''
  summary.value = ''
  const id = instanceId.value
  current.value = undefined
  changes.value = {}
  packs.value = []
  selection.value = ''
  if (!id) return
  perform(async () => {
    const ticket = generation
    const res = await shadersApi.list({ instanceId: id })
    if (ticket !== generation || id !== instanceId.value) return
    packs.value = res.packs
    active.value = res.active
    const name = [store.shaderTarget, res.active, ...res.packs].find(n => res.packs.includes(n))
    store.shaderTarget = ''
    if (name) await inspect(name)
  })
}
watch(instanceId, load, { immediate: true })
function switchPack(name: string) {
  if (busy.value) return
  if (dirty.value) return store.showNotice('请先保存或放弃当前更改')
  perform(() => inspect(name))
}
async function refresh(id: string, name: string, ticket: number) {
  const request = { instanceId: id, name }
  const [list, data] = await Promise.all([shadersApi.list(request), shadersApi.inspect(request)])
  if (ticket !== generation || id !== instanceId.value || name !== selection.value) return
  active.value = list.active
  packs.value = list.packs
  apply(data)
}
function publish(mode: 'translate' | 'sync' | 'restore' | 'activate') {
  const id = instanceId.value
  const name = selection.value
  if (!id || busy.value || dirty.value || !name) return
  perform(async () => {
    const ticket = generation
    const request = { instanceId: id, name }
    let message = ''
    switch (mode) {
      case 'translate':
        message = await translate(id, 'shader', name, shaderTargetLang.value)
        break
      case 'sync':
        await shadersApi.syncChinese(request)
        message = '已写入独立汉化包并在 Iris 中启用'
        break
      case 'restore':
        await shadersApi.restoreOriginal(request)
        message = '已清理汉化副本，原包与本地译文缓存保留'
        break
      case 'activate':
        await shadersApi.setActive({ instanceId: id, name: active.value === name ? '' : name })
    }
    if (ticket !== generation) return
    summary.value = message
    await refresh(id, name, ticket)
  })
}
function write(reset = false) {
  const id = instanceId.value
  if (!id || busy.value) return
  perform(async () => {
    const ticket = generation
    const data = await (reset ? shadersApi.resetConfig : shadersApi.saveConfig)({
      instanceId: id, name: selection.value, changes: changes.value, revision: current.value?.revision
    })
    if (ticket !== generation || id !== instanceId.value) return
    apply(data)
    store.showNotice(reset ? '已恢复光影默认值' : '已保存 ' + data.effectiveName + '.txt', 'success')
  })
}
</script>

<template>
  <div class="h-full overflow-y-auto px-6 pb-6 pt-1 text-xs">
    <div class="max-w-[1480px] mx-auto space-y-4">
      <div class="flex items-center gap-3">
        <SlidersHorizontal class="w-5 h-5 accent" />
        <h2 class="text-lg font-bold">光影调参台</h2>
        <span v-if="store.activeInstance" class="tag-badge truncate">{{ store.activeInstance.name }}</span>
        <span v-if="packs.length" class="ml-auto muted truncate">当前启用：{{ active || '无' }}</span>
        <button class="btn-ghost p-2" title="重新读取本地光影" :disabled="busy || !!dirty" @click="load"><RefreshCw class="w-4 h-4"/></button>
      </div>
      <section v-if="!packs.length" class="surface-card py-14 text-center space-y-4">
        <h3 class="text-sm font-bold">{{ pending ? '正在读取光影包…' : instanceId ? '这个实例中还没有光影包' : '先选择一个游戏实例' }}</h3>
        <button v-if="instanceId" class="btn-primary px-5 py-2" @click="store.openDownloadChannel('shader')">浏览光影包</button>
        <button v-else class="btn-primary px-5 py-2" @click="store.nav = 'instances'">前往实例库</button>
      </section>
      <section v-else class="surface-card p-4 space-y-3">
        <div class="flex items-center gap-2 flex-wrap">
          <EraSelect :model-value="selection" :groups="[{options:packs.map(value => ({ value, label:value }))}]" width-class="w-64" pill @update:model-value="switchPack"/>
          <button class="btn-secondary px-4 py-2" :disabled="busy || !pack || !!dirty" @click="publish('activate')">{{ active === selection ? '关闭光影' : '启用此包' }}</button>
          <div class="inline-flex items-center gap-1 p-0.5 rounded-full border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
            <button
              v-for="opt in [{ id: 'zh_cn', label: '简中' }, { id: 'zh_tw', label: '繁中' }, { id: 'en_us', label: 'EN' }]"
              :key="opt.id"
              type="button"
              class="px-2.5 py-1 rounded-full text-[11px] font-medium transition"
              :style="shaderTargetLang === opt.id ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 } : { color: 'var(--text-secondary)' }"
              :disabled="busy"
              @click="shaderTargetLang = opt.id as 'zh_cn' | 'zh_tw' | 'en_us'"
            >{{ opt.label }}</button>
          </div>
          <button class="btn-secondary px-4 py-2 inline-flex items-center gap-1.5" :disabled="busy || !pack || !!dirty" @click="publish('translate')"><Languages class="w-4 h-4"/>翻译光影 · 预览 {{ language }}</button>
          <button class="btn-ghost ml-auto px-3 py-2 inline-flex items-center gap-1.5" :disabled="busy || !pack" @click="confirmReset = true"><RotateCcw class="w-3.5 h-3.5"/>还原默认</button>
          <button v-if="dirty" class="btn-ghost px-3 py-2" @click="changes = {}; chosenProfile = ''">放弃更改</button>
          <button class="btn-primary px-5 py-2 inline-flex items-center gap-1.5" :disabled="busy || !dirty" @click="write()"><Save class="w-3.5 h-3.5"/>保存{{ dirty ? ' ('+dirty+')' : '' }}</button>
        </div>
        <div v-if="current" class="flex flex-wrap items-center gap-3 rounded-xl p-3" style="background:var(--bg-subtle)">
          <div class="flex-1 min-w-48" aria-live="polite">
            <div class="font-semibold" :class="{ accent: current.synced }">{{ status }}</div>
            <p v-if="current.synced" class="muted mt-1">独立汉化副本已写入 {{ current.languageKeys }} 键（含作者原文），多个光影包的汉化互不覆盖，切换光影不会撤掉汉化。</p>
            <p class="muted mt-1 break-all">设置文件：{{ current.effectiveName }}.txt</p>
            <p class="muted mt-1">原包保持不变。退出游戏后操作，游戏语言请选择简体中文。</p>
          </div>
          <button v-if="!current.synced" class="btn-primary px-3.5 py-2" :disabled="busy || !!dirty" @click="publish('sync')">生成汉化副本并启用</button>
          <button v-else-if="!current.inUse" class="btn-primary px-3.5 py-2" :disabled="busy || !!dirty" @click="publish('activate')">切换使用此汉化光影</button>
          <button v-if="current.synced" class="btn-secondary px-3 py-2" :disabled="busy || !!dirty" title="用最新译文缓存重建汉化副本" @click="publish('sync')">重新同步副本</button>
          <button v-if="current.hasCopy" class="btn-ghost px-3 py-2" :disabled="busy || !!dirty"
            title="保留当前参数，移除汉化副本" @click="publish('restore')">还原原包并清理副本</button>
        </div>
        <div v-if="confirmReset" class="flex items-center gap-3 rounded-xl p-3" style="background:var(--bg-subtle)">
          <span class="flex-1">删除 {{ current?.effectiveName }}.txt 中的全部覆盖项（含未知项）？</span>
          <button class="btn-secondary px-3 py-1.5" @click="confirmReset = false">取消</button>
          <button class="btn-primary px-3 py-1.5" :disabled="busy" @click="write(true)">确认还原</button>
        </div>
        <div v-if="presets.length" class="flex flex-wrap gap-1.5 items-center">
          <span class="muted mr-2">画质预设</span>
          <button v-for="[key, values] in presets" :key="key" :class="matching === key ? 'btn-primary' : 'btn-secondary'" class="px-4 py-1.5"
            @click="profile(key, values)">{{ label('profile.' + key, key) }}</button>
          <span v-if="!matching" class="tag-badge accent">自定义</span>
        </div>
        <p v-if="summary" class="muted">{{ summary }}</p>
        <p v-if="pack?.warning" class="text-amber-600">{{ pack.warning }}</p>
      </section>
      <div v-if="pack?.options.length" class="grid grid-cols-[200px_minmax(0,1fr)] gap-4 items-start">
        <aside class="surface-card p-3 space-y-1 sticky top-0 max-h-[65vh] overflow-auto">
          <label class="field-control flex items-center gap-2 px-3 mb-3">
            <Search class="w-4 h-4 muted shrink-0" />
            <input v-model="query" placeholder="搜索所有选项" class="min-w-0 w-full bg-transparent outline-none" />
          </label>
          <button class="menu" :class="{ selected: query || screen === '<all>' }" @click="navigate('<all>')">全部选项 · {{ pack.options.length }}</button>
          <button v-for="s in screens" :key="s.id" class="menu truncate" :class="{ selected: !query && screen === s.id }"
            :style="{ paddingLeft: 12 + Math.min(s.depth, 5)*12 + 'px' }" @click="navigate(s.id)">{{ s.id ? label('screen.' + s.id, s.id) : '主菜单' }}</button>
        </aside>
        <div class="grid gap-3" :style="{ gridTemplateColumns: 'repeat(' + columns + ',minmax(0,1fr))' }">
          <p v-if="!controls.length" class="muted p-4">没有匹配项，请尝试全部选项。</p>
          <template v-for="(slot, i) in controls" :key="slot.key + ':' + i">
            <button v-if="slot.child" class="surface-card surface-card-lift p-4 flex items-center justify-between font-semibold" @click="navigate(slot.child)">
              {{ label('screen.' + slot.child, slot.child) }}<ChevronRight class="w-4 h-4 accent"/>
            </button>
            <article v-else-if="slot.option" class="surface-card p-4 space-y-3 min-w-0" :title="label('option.' + slot.key + '.comment', slot.key)">
              <div class="flex gap-2 items-start">
                <div class="flex-1 min-w-0">
                  <h3 class="font-bold truncate text-[13px]">{{ label('option.' + slot.key, slot.key) }}</h3>
                  <p class="truncate muted mt-1 text-[11px]">{{ label('option.' + slot.key + '.comment', slot.key) }}</p>
                </div>
                <span class="tag-badge shrink-0" :class="{ 'text-amber-600':slot.option.impact === '高' }" title="显存与帧率影响估算">开销 {{ slot.option.impact }}</span>
              </div>
              <div v-if="slot.option.kind === 'toggle'" class="flex items-center justify-between h-9">
                <span class="muted">{{ value(slot.option) === 'true' ? '已开启' : '已关闭' }}</span>
                <button role="switch" :aria-label="slot.key" :aria-checked="value(slot.option) === 'true'" class="toggle"
                  @click="change(slot.option, value(slot.option) === 'true' ? 'false' : 'true')"><span/></button>
              </div>
              <div v-else-if="slot.option.kind === 'slider'" class="flex items-center gap-3 h-9">
                <input type="range" min="0" :max="slot.option.values.length - 1" :value="slot.option.values.indexOf(value(slot.option))"
                  class="flex-1 min-w-0 h-1.5 rounded-full" :aria-label="slot.key"
                  @input="change(slot.option, slot.option.values[Number(($event.target as HTMLInputElement).value)])" />
                <output class="tag-badge accent">{{ valueLabel(slot.option, value(slot.option)) }}</output>
              </div>
              <EraSelect v-else :model-value="value(slot.option)" :groups="[{ options:slot.option.values.map(v => ({ value:v, label:valueLabel(slot.option!, v) })) }]"
                @update:model-value="change(slot.option!, $event)" />
            </article>
            <div v-else aria-hidden="true" />
          </template>
        </div>
      </div>
      <details v-if="current" class="surface-card p-4" :open="!pack?.options.length">
        <summary class="cursor-pointer muted">现有覆盖项 · {{ Object.keys(current.overrides).length }}（只读）</summary>
        <p v-for="(v, k) in current.overrides" :key="k" class="mt-2 font-mono break-all">{{ k }}={{ v }}</p>
      </details>
      <ModLocalization />
    </div>
  </div>
</template>

<style scoped>
.muted { color: var(--text-muted); }
.accent { color: var(--accent); }
.menu { width:100%; border-radius:12px; text-align:left; padding:10px 12px; }
.menu:hover { background:var(--bg-hover); }
.selected { color:var(--accent); background:var(--bg-active); font-weight:600; }
.toggle { width:42px; padding:3px; background:var(--border-strong); border-radius:999px; transition:background .18s; }
.toggle span { display:block; width:17px; height:17px; border-radius:50%; background:white; transition:transform .2s; box-shadow:0 1px 4px #0002; }
.toggle[aria-checked=true] { background:var(--accent); }
.toggle[aria-checked=true] span { transform:translateX(19px); }
input[type=range] { accent-color:var(--accent); cursor:pointer; }
</style>
