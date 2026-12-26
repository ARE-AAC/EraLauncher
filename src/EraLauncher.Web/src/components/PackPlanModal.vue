<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { packUpdateApi } from '../api/packs'
import { computed, ref } from 'vue'
import { X, ShieldCheck } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bytes, type UpdatePlan } from '../api/packs'

const props = defineProps<{ plan: UpdatePlan }>()
const emit = defineEmits(['close', 'updated'])
const store = useAppStore()
const busy = ref(false)
const error = ref('')
const groups = computed(() => [
  ['新增', props.plan.toAdd], ['替换', props.plan.toUpdate], ['移除', props.plan.toRemove],
  ['保留本地或受保护文件', props.plan.skippedUserModified]
] as const)
async function apply() {
  busy.value = true
  error.value = ''
  try {
    const { instanceId, fingerprint } = props.plan
    await packUpdateApi.apply({ instanceId, fingerprint })
    await store.reloadInstances()
    store.showNotice('整合包已更新至 ' + props.plan.version, 'success')
    emit('updated')
    emit('close')
  } catch (e) { error.value = errorMessage(e) }
  finally { busy.value = false }
}
</script>

<template>
  <Teleport to="body">
    <div class="fixed inset-0 z-[90] bg-black/35 backdrop-blur-sm flex items-center justify-center p-6" @click.self="!busy && emit('close')">
      <section role="dialog" aria-modal="true" aria-label="确认整合包更新" class="popover-panel w-[640px] max-h-[84vh] overflow-auto p-6 space-y-4 text-xs" style="color:var(--text-primary)">
        <div class="flex gap-3 items-center">
          <ShieldCheck class="w-6 h-6" style="color:var(--accent)"/>
          <div class="flex-1">
            <h3 class="text-base font-bold">{{ plan.name }} · {{ plan.currentVersion || '首次同步' }} → {{ plan.version }}</h3>
            <p class="mt-1" style="color:var(--text-muted)">Minecraft {{ plan.mcVersion }} · {{ plan.loaderType }} {{ plan.loaderVersion }}</p>
          </div>
          <button class="btn-ghost p-2" :disabled="busy" aria-label="关闭" @click="emit('close')"><X class="w-4 h-4"/></button>
        </div>
        <p v-if="plan.changelog" class="whitespace-pre-wrap break-words leading-6">{{ plan.changelog }}</p>
        <div class="grid grid-cols-2 gap-3">
          <div class="rounded-2xl p-4" style="background:var(--bg-active)">实际下载 <b class="block mt-1 text-lg" style="color:var(--accent)">{{ bytes(plan.downloadBytes) }}</b></div>
          <div class="rounded-2xl p-4" style="background:var(--bg-subtle)">预计节省 <b class="block mt-1 text-lg">{{ bytes(plan.savedBytes) }}</b></div>
        </div>
        <div class="space-y-2">
          <details v-for="[title, paths] in groups" :key="title" :open="title === '移除' && !!paths.length" class="rounded-xl px-4 py-3" style="background:var(--bg-subtle)">
            <summary class="cursor-pointer font-semibold">{{ title }} · {{ paths.length }}</summary>
            <div class="mt-2 font-mono break-all max-h-40 overflow-auto" style="color:var(--text-secondary)">
              <p v-for="path in paths" :key="path">{{ path }}</p>
            </div>
          </details>
        </div>
        <p v-if="error" role="alert" class="text-rose-500">{{ error }}</p>
        <div class="flex gap-2 items-center">
          <span class="flex-1" style="color:var(--text-muted)">写入前自动备份并校验 SHA-256。请先退出游戏。</span>
          <button class="btn-secondary px-4 py-2" :disabled="busy" @click="emit('close')">关闭</button>
          <button class="btn-primary px-5 py-2" :disabled="busy || !!store.packProgress || !plan.hasUpdate" @click="apply">{{ plan.hasUpdate ? '确认更新' : '已是最新版本' }}</button>
        </div>
      </section>
    </div>
  </Teleport>
</template>
