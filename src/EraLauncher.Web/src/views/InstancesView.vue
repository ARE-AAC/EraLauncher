<script setup lang="ts">
import { ref } from 'vue'
import { Plus, FolderOpen, Trash2, Play, Share2 } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'

const emit = defineEmits<{ (e: 'open-import'): void; (e: 'open-export'): void }>()
const store = useAppStore()

const showCreate = ref(false)
const newName = ref('')
const newMcVersion = ref('1.21.1')
const newLoader = ref<'Vanilla' | 'NeoForge' | 'Forge' | 'Fabric'>('NeoForge')
const newLoaderVersion = ref('')
const newMemoryMb = ref(5120)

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
  <div class="h-full overflow-y-auto p-7 space-y-6">
    <div class="flex items-center justify-between">
      <div>
        <h2 class="text-2xl font-bold">实例与整合包库</h2>
        <p class="text-xs text-[var(--era-muted)] mt-1">支持零拷贝纳管已有目录，以及跨启动器全格式双向导入导出</p>
      </div>
      <div class="flex gap-2">
        <button @click="emit('open-import')" class="px-4 py-2 rounded-xl glass-panel hover:bg-white/10 text-xs font-medium flex items-center gap-1.5">
          <FolderOpen class="w-4 h-4" /> 导入 / 纳管
        </button>
        <button @click="showCreate = !showCreate" class="px-4 py-2 rounded-xl accent-btn text-xs flex items-center gap-1.5">
          <Plus class="w-4 h-4" /> 新建纯净/加载器实例
        </button>
      </div>
    </div>

    <div v-if="showCreate" class="glass-panel rounded-2xl p-5 grid grid-cols-6 gap-3 items-end">
      <div class="col-span-2">
        <label class="text-xs text-[var(--era-muted)]">实例名称</label>
        <input v-model="newName" placeholder="例如：中世纪工坊测试" class="mt-1 w-full bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-sm outline-none" />
      </div>
      <div>
        <label class="text-xs text-[var(--era-muted)]">MC 版本 (1.16.5-1.21.x)</label>
        <input v-model="newMcVersion" @input="newLoaderVersion = ''" class="mt-1 w-full bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-sm outline-none" />
      </div>
      <div>
        <label class="text-xs text-[var(--era-muted)]">加载器</label>
        <select v-model="newLoader" @change="newLoaderVersion = ''" class="mt-1 w-full bg-[#131720] text-white border border-white/10 rounded-lg px-3 py-2 text-sm outline-none">
          <option value="NeoForge">NeoForge</option>
          <option value="Fabric">Fabric</option>
          <option value="Forge">Forge</option>
          <option value="Vanilla">Vanilla 原版</option>
        </select>
      </div>
      <div>
        <label class="text-xs text-[var(--era-muted)]">加载器版本（留空自动）</label>
        <input v-model="newLoaderVersion" :disabled="newLoader === 'Vanilla'" placeholder="自动选最新" class="mt-1 w-full bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-sm outline-none disabled:opacity-40" />
      </div>
      <button @click="createInstance" class="py-2 rounded-lg accent-btn text-xs">确认创建</button>
    </div>

    <div class="grid grid-cols-3 gap-4">
      <div
        v-for="inst in store.instances"
        :key="inst.id"
        @click="store.setActiveInstance(inst.id)"
        class="glass-panel rounded-2xl p-5 cursor-pointer transition hover:-translate-y-0.5 flex flex-col justify-between gap-4"
        :class="store.activeInstance?.id === inst.id ? 'ring-1 ring-[var(--era-accent)]' : ''"
      >
        <div>
          <div class="flex items-center justify-between gap-2">
            <span class="font-bold text-base truncate">{{ inst.name }}</span>
            <span class="text-[10px] px-2 py-0.5 rounded-full bg-white/10 shrink-0">{{ inst.loaderType }}</span>
          </div>
          <div class="text-xs text-[var(--era-muted)] mt-1">MC {{ inst.mcVersion }} · {{ inst.modCount }} Mod · {{ inst.shaderCount }} 光影</div>
          <div class="text-[11px] text-[var(--era-muted)] mt-2 truncate font-mono opacity-70" :title="inst.gameDir">{{ inst.gameDir }}</div>
        </div>

        <div class="flex items-center justify-between pt-2 border-t border-white/10">
          <div class="flex gap-1.5">
            <button
              @click.stop="store.setActiveInstance(inst.id); store.nav = 'play'"
              class="px-3 py-1 rounded-lg bg-white/10 hover:bg-white/18 text-xs flex items-center gap-1"
            >
              <Play class="w-3 h-3" /> 选择
            </button>
            <button
              @click.stop="store.setActiveInstance(inst.id); emit('open-export')"
              class="px-2.5 py-1 rounded-lg bg-white/5 hover:bg-white/12 text-xs flex items-center gap-1"
            >
              <Share2 class="w-3 h-3" /> 导出
            </button>
          </div>
          <button @click.stop="removeInstance(inst.id, inst.isExternalManaged)" class="p-1.5 rounded-lg hover:bg-red-500/20 text-red-400">
            <Trash2 class="w-3.5 h-3.5" />
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
