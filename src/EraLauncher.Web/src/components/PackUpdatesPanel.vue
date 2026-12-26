<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { packUpdateApi } from '../api/packs'
import { computed, onMounted, ref } from 'vue'
import { RefreshCw, History, Link2 } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { checkPack, type UpdatePlan, type Backup } from '../api/packs'
import PackPlanModal from './PackPlanModal.vue'
import FeaturedPacksStrip from './FeaturedPacksStrip.vue'

const store = useAppStore()
const instance = computed(() => store.activeInstance)
const source = ref(instance.value?.updateManifestUrl || '')
const plan = ref<UpdatePlan>()
const backups = ref<Backup[]>([])
const confirmId = ref('')
const error = ref('')
const busy = ref(false)
const disabled = computed(() => busy.value || !!store.packProgress)
async function refresh() {
  if (!instance.value?.packVersion) return
  try { backups.value = await packUpdateApi.listBackups({ instanceId: instance.value.id }) }
  catch (e) { error.value = errorMessage(e) }
}
onMounted(refresh)
async function run(action: 'bind' | 'unbind' | 'check' | 'installFromManifest' | 'rollback') {
  busy.value = true
  error.value = ''
  const instanceId = instance.value?.id
  try {
    if (action === 'check') {
      if (!instanceId) return
      plan.value = await checkPack(instanceId)
      return
    }
    const result = action === 'installFromManifest'
      ? await packUpdateApi.installFromManifest({ source: source.value.trim() })
      : await packUpdateApi[action]({ instanceId: instanceId || '', source: source.value.trim(), backupId: confirmId.value })
    await store.reloadInstances()
    if (action === 'installFromManifest') await store.setActiveInstance(result.id)
    source.value = result.updateManifestUrl || ''
    confirmId.value = ''
    await refresh()
    if (action === 'bind') plan.value = await checkPack(result.id)
    else store.showNotice(({ unbind:'已解除订阅，现有文件保留', rollback:'已恢复整合包版本', installFromManifest:'已安装并订阅新实例', check:'' })[action], 'success')
  } catch (e) { error.value = errorMessage(e) }
  finally { busy.value = false }
}
</script>

<template>
  <div class="space-y-4 text-xs">
    <section class="surface-card p-5 space-y-4">
      <div class="flex items-center gap-2">
        <Link2 class="w-5 h-5" style="color:var(--accent)"/>
        <h3 class="font-bold text-sm">订阅整合包</h3>
        <span class="tag-badge">{{ instance?.packVersion || '尚未同步' }}</span>
        <button v-if="instance?.updateManifestUrl" class="btn-ghost px-3 py-2 ml-auto" :disabled="disabled" @click="run('unbind')">解除订阅</button>
      </div>
      <input v-model="source" class="field-control px-4 w-full" placeholder="GitHub 仓库 owner/repo 或 pack-manifest.json 的 HTTPS 地址" />
      <FeaturedPacksStrip mode="chips" @pick="source = $event" />
      <div class="flex items-center flex-wrap gap-2">
        <span class="flex-1" style="color:var(--text-muted)">新建独立实例，或为当前实例绑定后先预览差量。</span>
        <button class="btn-secondary px-4 py-2" :disabled="disabled || !instance || !source.trim()" @click="run('bind')">绑定并预览</button>
        <button class="btn-primary px-4 py-2" :disabled="disabled || !source.trim()" @click="run('installFromManifest')">安装为新实例</button>
      </div>
    </section>
    <section v-if="instance?.updateManifestUrl" class="surface-card p-5 flex gap-3 items-center">
      <div class="flex-1 min-w-0">
        <h3 class="font-bold text-sm">{{ instance.name }} · {{ instance.packVersion || '首次同步' }}</h3>
        <p class="mt-1.5 truncate" :title="instance.updateManifestUrl" style="color:var(--text-muted)">{{ instance.updateManifestUrl }}</p>
      </div>
      <button class="btn-primary inline-flex items-center gap-2 px-4 py-2" :disabled="disabled" @click="run('check')"><RefreshCw class="w-4 h-4" :class="busy ? 'animate-spin':''"/>检查更新</button>
    </section>
    <p v-if="error" role="alert" class="text-rose-500">{{ error }}</p>
    <section v-if="instance" class="surface-card p-5 space-y-4">
      <h3 class="font-bold text-sm flex items-center gap-2"><History class="w-4 h-4"/>版本备份</h3>
      <p v-if="!backups.length" style="color:var(--text-muted)">暂无更新备份。首次安装完成后，每次更新都会记录上一个版本。</p>
      <div v-for="b in backups" :key="b.id" class="flex items-center gap-3">
        <b class="tag-badge">{{ b.version }}</b>
        <span class="flex-1">{{ new Date(b.createdAt).toLocaleString() }}</span>
        <template v-if="confirmId === b.id">
          <span>恢复到 {{ b.version }}？</span>
          <button class="btn-secondary px-3 py-1.5" @click="confirmId = ''">取消</button>
          <button class="btn-primary px-3 py-1.5" :disabled="disabled" @click="run('rollback')">确认回滚</button>
        </template>
        <button v-else class="btn-secondary px-4 py-1.5" :disabled="disabled" @click="confirmId = b.id">恢复此版本</button>
      </div>
    </section>
    <PackPlanModal v-if="plan" :plan="plan" @close="plan = undefined" @updated="refresh"/>
  </div>
</template>
