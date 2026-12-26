<script setup lang="ts">
import { ref } from 'vue'
import { Plus, FolderOpen, Trash2, Play, Share2, AlertTriangle } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'
import EraSelect, { type SelectOptionGroup } from '../components/EraSelect.vue'
import EraVersionPicker from '../components/EraVersionPicker.vue'

const emit = defineEmits<{ (e: 'open-import'): void; (e: 'open-export'): void }>()
const store = useAppStore()

const showCreate = ref(false)
const newName = ref('')
const newMcVersion = ref('1.21.1')
const newLoader = ref<'Vanilla' | 'NeoForge' | 'Forge' | 'Fabric'>('NeoForge')
const newLoaderVersion = ref('')
const newMemoryMb = ref(5120)

const loaderGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'NeoForge', label: 'NeoForge' },
      { value: 'Fabric', label: 'Fabric' },
      { value: 'Forge', label: 'Forge' },
      { value: 'Vanilla', label: 'Vanilla 原版' }
    ]
  }
]

async function createInstance() {
  if (!newName.value.trim()) return
  try {
    const inst = await bridge.call<any>('instances.create', {
      name: newName.value.trim(),
      mcVersion: newMcVersion.value.trim(),
      loaderType: newLoader.value,
      loaderVersion: newLoader.value === 'Vanilla' || !newLoaderVersion.value.trim() ? undefined : newLoaderVersion.value.trim(),
      memoryMb: newMemoryMb.value
    })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    showCreate.value = false
    newName.value = ''
    store.showNotice(`已创建实例「${inst.name}」`, 'success')
  } catch (e: any) {
    store.showNotice(e.message || '创建失败', 'error')
  }
}

async function removeInstance(id: string, isExternal: boolean) {
  await bridge.call('instances.delete', { id, deleteDiskFiles: false })
  await store.reloadInstances()
  store.showNotice(isExternal ? '已取消纳管（未删除磁盘原目录）' : '已移除实例索引', 'info')
}
</script>

<template>
  <div class="h-full overflow-y-auto p-6">
    <div class="max-w-5xl mx-auto space-y-5">
      <div class="flex items-center justify-between">
        <div>
          <h2 class="text-lg font-semibold">实例与整合包库</h2>
          <p class="text-xs mt-0.5" style="color: var(--text-muted);">支持零拷贝纳管已有目录，以及跨启动器全格式双向导入导出</p>
        </div>
        <div class="flex gap-2">
          <button @click="emit('open-import')" class="btn-secondary px-3.5 py-1.5 text-xs flex items-center gap-1.5">
            <FolderOpen class="w-3.5 h-3.5" /> 导入 / 纳管
          </button>
          <button @click="showCreate = !showCreate" class="btn-primary px-3.5 py-1.5 text-xs flex items-center gap-1.5">
            <Plus class="w-3.5 h-3.5" /> 新建实例
          </button>
        </div>
      </div>

      <div v-if="showCreate" class="surface-card p-4 grid grid-cols-12 gap-3 items-end">
        <div class="col-span-3 space-y-1">
          <label class="text-[11px]" style="color: var(--text-muted);">实例名称</label>
          <input v-model="newName" placeholder="例如：中世纪工坊测试" class="field-control w-full px-3 text-xs" />
        </div>
        <div class="col-span-3 space-y-1">
          <label class="text-[11px]" style="color: var(--text-muted);">Minecraft 版本</label>
          <EraVersionPicker v-model="newMcVersion" :versions="store.officialReleaseVersions" @commit="newLoaderVersion = ''" />
        </div>
        <div class="col-span-2 space-y-1">
          <label class="text-[11px]" style="color: var(--text-muted);">加载器</label>
          <EraSelect :model-value="newLoader" :groups="loaderGroups" @update:model-value="newLoader = $event as any; newLoaderVersion = ''" />
        </div>
        <div class="col-span-2 space-y-1">
          <label class="text-[11px]" style="color: var(--text-muted);">加载器版本（留空自动）</label>
          <input v-model="newLoaderVersion" :disabled="newLoader === 'Vanilla'" placeholder="自动选最新" class="field-control w-full px-2.5 text-xs disabled:opacity-45" />
        </div>
        <div class="col-span-2">
          <button @click="createInstance" class="btn-primary w-full h-[34px] text-xs">确认创建</button>
        </div>
      </div>

      <div class="grid grid-cols-3 gap-3.5">
        <div
          v-for="inst in store.instances"
          :key="inst.id"
          @click="store.setActiveInstance(inst.id)"
          class="surface-card p-4 cursor-pointer transition flex flex-col justify-between gap-3.5"
          :style="store.activeInstance?.id === inst.id ? { borderColor: 'var(--accent)' } : {}"
        >
          <div>
            <div class="flex items-center justify-between gap-2">
              <span class="font-semibold text-sm truncate">{{ inst.name }}</span>
              <span class="tag-badge shrink-0">{{ inst.loaderType }}</span>
            </div>
            <div class="text-xs mt-1" style="color: var(--text-secondary);">MC {{ inst.mcVersion }} · {{ inst.modCount }} Mod · {{ inst.shaderCount }} 光影</div>
            <div class="text-[11px] mt-1.5 truncate font-mono" style="color: var(--text-muted);" :title="inst.gameDir">{{ inst.gameDir }}</div>
          </div>

          <div class="flex items-center justify-between pt-2.5 border-t" style="border-color: var(--border-subtle);">
            <div class="flex gap-1.5">
              <button
                @click.stop="store.setActiveInstance(inst.id); store.nav = 'play'"
                class="btn-secondary px-2.5 py-1 text-[11px] flex items-center gap-1"
              >
                <Play class="w-3 h-3" /> 选择
              </button>
              <button
                @click.stop="store.setActiveInstance(inst.id); emit('open-export')"
                class="btn-secondary px-2 py-1 text-[11px] flex items-center gap-1"
              >
                <Share2 class="w-3 h-3" /> 导出
              </button>
              <button
                @click.stop="store.analyzeInstanceCrash(inst.id)"
                class="btn-secondary px-2 py-1 text-[11px] flex items-center gap-1"
                title="分析该实例崩溃日志"
              >
                <AlertTriangle class="w-3 h-3" />
              </button>
            </div>
            <button @click.stop="removeInstance(inst.id, inst.isExternalManaged)" class="btn-ghost p-1.5 text-rose-500" title="移除实例">
              <Trash2 class="w-3.5 h-3.5" />
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
