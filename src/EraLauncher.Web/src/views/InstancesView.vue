<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { instancesApi } from '../api/instances'
import PackUpdatesPanel from '../components/PackUpdatesPanel.vue'
import DlcPanel from '../components/DlcPanel.vue'
import CreatorPanel from '../components/CreatorPanel.vue'
import ModLocalization from '../components/ModLocalization.vue'
import InstanceUninstallModal from '../components/InstanceUninstallModal.vue'
import InstanceContentModal from '../components/InstanceContentModal.vue'
import { ref } from 'vue'
import { Plus, FolderOpen, Trash2, Play, Share2, AlertTriangle, Layers, Package } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import type { EraInstance } from '../stores/models'
import EraSelect, { type SelectOptionGroup } from '../components/EraSelect.vue'
import EraVersionPicker from '../components/EraVersionPicker.vue'

const emit = defineEmits<{ (e: 'open-import'): void; (e: 'open-export'): void }>()
const store = useAppStore()

const sections = ['我的实例', '整合包更新', 'DLC 拓展中心', '创作者发包']
const section = ref(0)
const showCreate = ref(false)
const newName = ref('')
const newMcVersion = ref('1.21.1')
const newLoader = ref<'Vanilla' | 'NeoForge' | 'Forge' | 'Fabric'>('NeoForge')
const newLoaderVersion = ref('')
const newMemoryMb = ref(5120)
const uninstallTarget = ref<EraInstance | null>(null)
const contentTarget = ref<EraInstance | null>(null)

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
    const inst = await instancesApi.create({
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
  } catch (e) {
    store.showNotice(errorMessage(e) || '创建失败', 'error')
  }
}

function openUninstall(inst: EraInstance) {
  uninstallTarget.value = inst
}

function openContent(inst: EraInstance) {
  contentTarget.value = inst
}
</script>

<template>
  <div class="h-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-[1220px] mx-auto space-y-5">
      <div class="flex items-center justify-between flex-wrap gap-3">
        <nav class="inline-flex items-center gap-1 p-1.5 rounded-full border backdrop-blur-xl shadow-sm" style="background:var(--bg-surface); border-color:var(--border-subtle)">
          <button v-for="(item, index) in sections" :key="item" class="h-8 px-4 rounded-full text-xs font-medium transition hover:bg-[var(--bg-hover)]"
            :style="section === index ? { background:'var(--bg-active)', color:'var(--accent)', fontWeight:600 } : {color:'var(--text-secondary)'}"
            :aria-pressed="section === index" @click="section = index">{{ item }}</button>
        </nav>
        <EraSelect v-if="section && store.activeInstance" :model-value="store.activeInstance.id" width-class="w-60" pill
          :groups="[{ options:store.instances.map(i => ({ value:i.id, label:i.name + ' · ' + i.mcVersion })) }]"
          @update:model-value="store.setActiveInstance"/>
      </div>
      <PackUpdatesPanel v-if="section === 1" :key="'pack'+store.activeInstance?.id"/>
      <DlcPanel v-else-if="section === 2" :key="'dlc'+store.activeInstance?.id"/>
      <CreatorPanel v-else-if="section === 3" :key="'create'+store.activeInstance?.id"/>
      <template v-else>
      <div class="flex items-center justify-between">
        <div>
          <h2 class="text-lg font-bold flex items-center gap-2">
            <Layers class="w-4 h-4" style="color: var(--accent);" />
            <span>实例与整合包库</span>
          </h2>
          <p class="text-xs mt-0.5" style="color: var(--text-muted);">零拷贝纳管本机整合包目录，或一键双向导入 / 导出 PCL2、Modrinth、CurseForge 与 HMCL 格式</p>
        </div>
        <div class="flex gap-2">
          <button @click="emit('open-import')" class="btn-secondary px-4 py-2 text-xs flex items-center gap-1.5">
            <FolderOpen class="w-3.5 h-3.5" /> 导入 / 纳管
          </button>
          <button @click="showCreate = !showCreate" class="btn-primary px-4 py-2 text-xs flex items-center gap-1.5">
            <Plus class="w-3.5 h-3.5" /> 新建实例
          </button>
        </div>
      </div>

      <ModLocalization />
      <div v-if="showCreate" class="surface-card p-5 grid grid-cols-12 gap-3 items-end">
        <div class="col-span-3 space-y-1.5">
          <label class="text-[11px]" style="color: var(--text-muted);">实例名称</label>
          <input v-model="newName" placeholder="例如：中世纪工坊测试" class="field-control w-full px-3.5 text-xs" />
        </div>
        <div class="col-span-3 space-y-1.5">
          <label class="text-[11px]" style="color: var(--text-muted);">Minecraft 版本</label>
          <EraVersionPicker v-model="newMcVersion" :versions="store.officialReleaseVersions" @commit="newLoaderVersion = ''" />
        </div>
        <div class="col-span-2 space-y-1.5">
          <label class="text-[11px]" style="color: var(--text-muted);">加载器</label>
          <EraSelect :model-value="newLoader" :groups="loaderGroups" @update:model-value="newLoader = $event as typeof newLoader; newLoaderVersion = ''" />
        </div>
        <div class="col-span-2 space-y-1.5">
          <label class="text-[11px]" style="color: var(--text-muted);">加载器版本（留空自动）</label>
          <input v-model="newLoaderVersion" :disabled="newLoader === 'Vanilla'" placeholder="自动选最新" class="field-control w-full px-3 text-xs disabled:opacity-45" />
        </div>
        <div class="col-span-2">
          <button @click="createInstance" class="btn-primary w-full h-[38px] text-xs">确认创建</button>
        </div>
      </div>

      <div v-if="store.instances.length === 0" class="surface-card p-12 text-center space-y-4">
        <img src="/brand/era-mascot.png" alt="" class="w-24 h-24 mx-auto object-contain animate-mascot-float" />
        <div class="space-y-1">
          <div class="font-bold text-base">实例库里还没有世界哦</div>
          <div class="text-xs" style="color: var(--text-muted);">点击右上角「导入 / 纳管」可直接挂载本机已有的整合包目录，或前往「资源」下载新版本</div>
        </div>
      </div>

      <div v-else class="grid grid-cols-3 gap-4">
        <div
          v-for="inst in store.instances"
          :key="inst.id"
          @click="store.setActiveInstance(inst.id)"
          class="surface-card surface-card-lift p-5 cursor-pointer flex flex-col justify-between gap-4"
          :style="store.activeInstance?.id === inst.id ? { borderColor: 'var(--accent)', boxShadow: '0 0 0 2px var(--accent-soft)' } : {}"
        >
          <div>
            <div class="flex items-center justify-between gap-2">
              <span class="font-bold text-sm truncate">{{ inst.name }}</span>
              <span class="tag-badge shrink-0" style="color: var(--accent); background: var(--bg-active);">{{ inst.loaderType }}</span>
            </div>
            <div class="text-xs mt-1.5" style="color: var(--text-secondary);">MC {{ inst.mcVersion }} · {{ inst.modCount }} Mod · {{ inst.shaderCount }} 光影</div>
            <div class="text-[11px] mt-2 truncate font-mono" style="color: var(--text-muted);" :title="inst.gameDir">{{ inst.gameDir }}</div>
          </div>

          <div class="flex items-center justify-between pt-3 border-t" style="border-color: var(--border-subtle);">
            <div class="flex gap-1.5">
              <button @click.stop="store.setActiveInstance(inst.id); store.nav = 'play'" class="btn-primary px-3 py-1.5 text-[11px] flex items-center gap-1">
                <Play class="w-3 h-3 fill-current" /> 选定
              </button>
              <button @click.stop="openContent(inst)" class="btn-secondary px-2.5 py-1.5 text-[11px] flex items-center gap-1" title="管理与卸载 Mod / 光影 / 资源包 / 存档">
                <Package class="w-3 h-3" /> 内容
              </button>
              <button @click.stop="store.setActiveInstance(inst.id); emit('open-export')" class="btn-secondary px-2.5 py-1.5 text-[11px] flex items-center gap-1">
                <Share2 class="w-3 h-3" /> 导出
              </button>
              <button @click.stop="store.analyzeInstanceCrash(inst.id)" class="btn-secondary px-2.5 py-1.5 text-[11px] flex items-center gap-1" title="崩溃分析">
                <AlertTriangle class="w-3 h-3" />
              </button>
            </div>
            <button @click.stop="openUninstall(inst)" class="btn-ghost p-2 text-rose-500" title="移除或卸载实例">
              <Trash2 class="w-3.5 h-3.5" />
            </button>
          </div>
        </div>
      </div>
      </template>
      <InstanceUninstallModal
        v-if="uninstallTarget"
        :instance="uninstallTarget"
        @close="uninstallTarget = null"
      />
      <InstanceContentModal
        v-if="contentTarget"
        :instance="contentTarget"
        @close="contentTarget = null"
      />
    </div>
  </div>
</template>
