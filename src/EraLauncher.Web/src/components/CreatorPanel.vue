<script setup lang="ts">
import { t } from '../i18n'
import { errorMessage } from '../api/bridge'
import { dialogApi } from '../api/app'
import { packPublishApi } from '../api/packs'
import { reactive, ref, computed } from 'vue'
import { FolderOpen, PackagePlus } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import type { PublishReport } from '../api/packs'
import EraSelect from './EraSelect.vue'

const store = useAppStore()
const inst = computed(() => store.activeInstance)
const mode = ref<'pack' | 'dlc'>('pack')
const form = reactive({
  input: '', output: '', previous: '', packId: inst.value?.packId || '', name: inst.value?.name || '', version: '',
  mcVersion: inst.value?.mcVersion || '', loaderType: inst.value?.loaderType as string || 'Vanilla', loaderVersion: inst.value?.loaderVersion || '',
  changelog: '', baseUrl: '', dlcCatalogUrl: inst.value?.dlcCatalogUrl || '', modrinth: false,
  dlcId: '', tier: '1', requiresPackMinVersion: '', conflictsWith: '', tags: ''
})
const result = ref<PublishReport>()
const error = ref('')
const busy = ref(false)
const fromInstance = computed(() => mode.value === 'pack' && !form.input && !!inst.value)
const enabled = computed(() => (form.input || fromInstance.value) && form.output && form.packId && form.name && form.version &&
  form.baseUrl && (mode.value === 'dlc' ? form.dlcId : fromInstance.value || form.mcVersion))
const fields = [
  { key:'input', title:'dialog.input' }, { key:'output', title:'dialog.output' }, { key:'previous', title:'dialog.previous' }
] as const
async function choose(key: typeof fields[number]['key'], title:string) {
  try {
    const res = await (key === 'previous' ? dialogApi.pickFile : dialogApi.pickFolder)({ title, filter:'JSON|*.json' })
    if (res.path) form[key] = res.path
  } catch (e) { error.value = errorMessage(e) }
}
function split(text:string) { return text.split(/[,，]/).map(s => s.trim()).filter(Boolean) }
async function build() {
  result.value = undefined
  error.value = ''
  busy.value = true
  try {
    result.value = await (mode.value === 'pack' ? packPublishApi.buildManifest : packPublishApi.buildDlc)({
      ...form, instanceId:fromInstance.value ? inst.value?.id : undefined, tier:Number(form.tier),
      loaderVersion:form.loaderVersion || null, dlcCatalogUrl:form.dlcCatalogUrl || null,
      tags:split(form.tags), conflictsWith:split(form.conflictsWith), requiresPackMinVersion:form.requiresPackMinVersion || null
    })
  } catch (e) { error.value = errorMessage(e) }
  finally { busy.value = false }
}
</script>

<template>
  <div class="text-xs space-y-4">
    <section class="surface-card p-5 space-y-4">
      <div class="flex items-center gap-3">
        <PackagePlus class="w-5 h-5" style="color:var(--accent)"/>
        <h3 class="font-bold text-sm flex-1">创作者发包 · era-pack</h3>
        <button v-for="m in (['pack','dlc'] as const)" :key="m" :class="mode === m ? 'btn-primary':'btn-secondary'" class="px-4 py-2"
          @click="mode = m; result = undefined; form.previous = ''; form.input = ''; error = ''">{{ m === 'pack' ? '整合包清单':'DLC 拓展包' }}</button>
      </div>
      <div class="grid grid-cols-3 gap-3">
        <label>整合包 ID<input v-model.trim="form.packId" class="field-control" placeholder="稳定且唯一的标识"/></label>
        <label>{{ mode === 'pack' ? '整合包名称':'拓展名称' }}<input v-model.trim="form.name" class="field-control"/></label>
        <label>发布版本<input v-model.trim="form.version" class="field-control" placeholder="1.0.0"/></label>
      </div>
      <div v-for="f in fields" :key="f.key" class="flex items-center gap-2">
        <span class="w-28">{{ t(f.title) }}</span>
        <input v-model.trim="form[f.key]" class="field-control px-3 flex-1 min-w-0" :placeholder="f.key === 'input' && fromInstance ? '使用当前实例：' + inst?.name : f.key === 'previous' ? (mode === 'pack' ? 'pack-manifest.json':'dlc-catalog.json') : '请选择本地目录'" />
        <button class="btn-secondary flex gap-1.5 px-4 py-2" @click="choose(f.key,t(f.title))"><FolderOpen class="w-4 h-4"/>选择</button>
      </div>
      <label>下载 URL 前缀<input v-model.trim="form.baseUrl" class="field-control" placeholder="https://github.com/owner/repo/releases/download/tag/" /></label>
      <template v-if="mode === 'pack'">
        <div v-if="!fromInstance" class="grid grid-cols-3 gap-3">
          <label>MC 版本<input v-model.trim="form.mcVersion" class="field-control"/></label>
          <label>加载器<EraSelect v-model="form.loaderType" :groups="[{options:['Vanilla','Fabric','Forge','NeoForge','Quilt'].map(value=>({value,label:value}))}]"/></label>
          <label>加载器版本<input v-model.trim="form.loaderVersion" class="field-control"/></label>
        </div>
        <label>DLC 目录地址（可选）<input v-model.trim="form.dlcCatalogUrl" class="field-control" placeholder="https://…/dlc-catalog.json"/></label>
        <button role="switch" :aria-checked="form.modrinth" class="px-4 py-2" :class="form.modrinth ? 'btn-primary':'btn-secondary'" @click="form.modrinth = !form.modrinth">Modrinth 哈希反查 · {{ form.modrinth ? '已启用':'已关闭' }}</button>
      </template>
      <template v-else>
        <div class="grid grid-cols-3 gap-3">
          <label>DLC ID<input v-model.trim="form.dlcId" class="field-control"/></label>
          <label>保护级别<EraSelect v-model="form.tier" :groups="[{options:[{value:'1',label:'Tier 1 · 无损'},{value:'2',label:'Tier 2 · 自动备份'},{value:'3',label:'Tier 3 · 世界保险库'}]}]"/></label>
          <label>最低本体版本<input v-model.trim="form.requiresPackMinVersion" class="field-control"/></label>
        </div>
        <div class="grid grid-cols-2 gap-3">
          <label>冲突 DLC ID（逗号分隔）<input v-model="form.conflictsWith" class="field-control"/></label>
          <label>标签（逗号分隔）<input v-model="form.tags" class="field-control"/></label>
        </div>
      </template>
      <label>{{ mode === 'pack' ? '更新日志':'拓展简介' }}<textarea v-model="form.changelog" class="field-control py-2 !h-20"/></label>
      <div class="flex items-center gap-3">
        <p class="flex-1 leading-5" style="color:var(--text-muted)">自动剔除存档、账户、日志、地图和隔离仓。生成后请检查 upload 目录；不会自动上传。</p>
        <button class="btn-primary px-5 py-2" :disabled="!enabled || busy || !!store.packProgress" @click="build">{{ busy ? '正在生成…':'生成发布文件' }}</button>
      </div>
      <p role="alert" v-if="error" class="text-rose-500">{{ error }}</p>
    </section>
    <section v-if="result" class="surface-card p-5 space-y-2">
      <h3 class="font-semibold text-sm">生成完成 · 待上传 {{ result.uploadFiles }} 个文件</h3>
      <p>新增 {{ result.added.length }} · 修改 {{ result.updated.length }} · 删除 {{ result.removed.length }} · 直链命中 {{ result.publicHits }} · 隐私过滤 {{ result.privateSkipped }}</p>
      <p class="font-mono break-all">{{ result.manifest }}</p>
      <p class="font-mono break-all">{{ result.bundle }}</p>
      <p class="font-mono break-all">SHA-256 {{ result.sha256 }}</p>
      <p style="color:var(--text-muted)">将 upload 内的文件逐个添加到 Release。增量发布时请保留旧版本下载地址。</p>
    </section>
  </div>
</template>

<style scoped>
label { display:grid; gap:6px; min-width:0; color:var(--text-secondary); }
label .field-control { width:100%; padding-inline:12px; }
</style>
