<script setup lang="ts">
import { ref } from 'vue'
import { X, Upload, Download, ShieldCheck, AlertTriangle, FolderOpen } from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'

const props = defineProps<{ mode: 'import' | 'export' }>()
const emit = defineEmits<{ (e: 'close'): void }>()
const store = useAppStore()

const activeTab = ref<'import' | 'export'>(props.mode)
const importPath = ref('')
const inspected = ref<any>(null)
const importWarnings = ref<string[]>([])
const customName = ref('')
const busy = ref(false)

const exportFormat = ref('Pcl2LiteImport')
const exportName = ref(store.activeInstance?.name || '我的整合包')
const exportVersion = ref('1.0.0')
const exportAuthor = ref(store.activeAccount?.username || 'EraUser')
const includeSaves = ref(false)
const includeVanillaBackup = ref(false)
const exportResult = ref<any>(null)

const exportFormats = [
  { id: 'Pcl2LiteImport', title: 'PCL2 轻量导入包（推荐分享）', desc: '生成 mcbbs.packmeta + manifest.json，公共模组自动联网下载，拖进 PCL2 秒装' },
  { id: 'Pcl2OfflineEulaSafe', title: 'PCL2 整合包离线包（EULA 合规）', desc: '完整打包 .minecraft/versions/<名>/ 与 PCL/Setup.ini，放入 PCL2 直接识别' },
  { id: 'ModrinthMrpack', title: 'Modrinth 标准包 (.mrpack)', desc: '生成 modrinth.index.json，兼容 Modrinth App / Prism / HMCL' },
  { id: 'McbbsHmclZip', title: 'MCBBS / HMCL 通用整合包 (.zip)', desc: '兼容 HMCL / BakaXL / PCL2 全家桶' },
  { id: 'CurseForgeZip', title: 'CurseForge 整合包 (.zip)', desc: '标准 manifest.json + overrides 结构' },
  { id: 'PrismMultiMcZip', title: 'Prism / MultiMC 实例包 (.zip)', desc: '生成 mmc-pack.json + instance.cfg 完整实例' }
]

async function pickImportArchive() {
  const res = await bridge.call<{ path: string | null }>('dialog.pickFile', {
    title: '选择整合包压缩文件（支持 .zip / .mrpack）',
    filter: '整合包文件|*.zip;*.mrpack|所有文件|*.*'
  })
  if (!res.path) return
  importPath.value = res.path
  await sniffSource()
}

async function pickExternalFolder() {
  const res = await bridge.call<{ path: string | null }>('dialog.pickFolder', {
    title: '选择已有整合包或 .minecraft 根目录（如 D:\\Games\\波西米亚纪年）'
  })
  if (!res.path) return
  busy.value = true
  try {
    const inst = await bridge.call<any>('instances.adopt', { path: res.path })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(`已零拷贝纳管「${inst.name}」（${inst.modCount} 个 Mod）`, 'success')
    emit('close')
  } catch (e: any) {
    store.showNotice(e.message || '纳管目录失败', 'error')
  } finally {
    busy.value = false
  }
}

async function sniffSource() {
  if (!importPath.value) return
  busy.value = true
  inspected.value = null
  importWarnings.value = []
  try {
    inspected.value = await bridge.call('modpacks.inspect', { path: importPath.value })
    customName.value = inspected.value?.name || ''
  } catch (e: any) {
    store.showNotice(e.message || '嗅探整合包失败', 'error')
  } finally {
    busy.value = false
  }
}

async function runImport() {
  if (!importPath.value) return
  busy.value = true
  importWarnings.value = []
  try {
    const res = await bridge.call<any>('modpacks.import', {
      path: importPath.value,
      customName: customName.value || undefined
    })
    await store.reloadInstances()
    await store.setActiveInstance(res.instance.id)
    if (res.warnings?.length) {
      importWarnings.value = res.warnings
      store.showNotice(`已导入「${res.instance.name}」，请查看下方注意事项`, 'info')
    } else {
      store.showNotice(`成功导入「${res.instance.name}」`, 'success')
      emit('close')
    }
  } catch (e: any) {
    store.showNotice(e.message || '导入失败', 'error')
  } finally {
    busy.value = false
    store.taskProgress = null
  }
}

async function runExport() {
  if (!store.activeInstance) {
    store.showNotice('当前没有选中的实例可导出', 'error')
    return
  }
  const ext = exportFormat.value === 'ModrinthMrpack' ? 'mrpack' : 'zip'
  const save = await bridge.call<{ path: string | null }>('dialog.saveFile', {
    title: '选择整合包导出保存位置',
    defaultName: `${exportName.value}-${exportVersion.value}.${ext}`,
    filter: ext === 'mrpack' ? 'Modrinth 整合包|*.mrpack' : 'ZIP 整合包|*.zip'
  })
  if (!save.path) return

  busy.value = true
  try {
    exportResult.value = await bridge.call('modpacks.export', {
      instanceId: store.activeInstance.id,
      targetFormat: exportFormat.value,
      outputZipPath: save.path,
      packName: exportName.value,
      packVersion: exportVersion.value,
      author: exportAuthor.value,
      includeSaves: includeSaves.value,
      includeVanillaRuntimeForPersonalBackup: includeVanillaBackup.value
    })
    store.showNotice('整合包导出完成！', 'success')
  } catch (e: any) {
    store.showNotice(e.message || '导出失败', 'error')
  } finally {
    busy.value = false
    store.taskProgress = null
  }
}
</script>

<template>
  <div class="fixed inset-0 z-50 bg-black/65 backdrop-blur-sm flex items-center justify-center p-6">
    <div class="glass-panel rounded-2xl w-full max-w-2xl max-h-[86vh] flex flex-col overflow-hidden shadow-2xl">
      <div class="px-5 py-4 border-b border-white/10 flex items-center justify-between">
        <div class="flex gap-2">
          <button
            @click="activeTab = 'import'"
            class="px-3.5 py-1.5 rounded-lg text-xs font-semibold flex items-center gap-1.5 transition"
            :class="activeTab === 'import' ? 'bg-white/15 text-white' : 'text-[var(--era-muted)] hover:bg-white/5'"
          >
            <Upload class="w-3.5 h-3.5" /> 全格式导入 / 纳管
          </button>
          <button
            @click="activeTab = 'export'"
            class="px-3.5 py-1.5 rounded-lg text-xs font-semibold flex items-center gap-1.5 transition"
            :class="activeTab === 'export' ? 'bg-white/15 text-white' : 'text-[var(--era-muted)] hover:bg-white/5'"
          >
            <Download class="w-3.5 h-3.5" /> 反向导出（含 PCL2）
          </button>
        </div>
        <button @click="emit('close')" class="w-7 h-7 rounded-lg hover:bg-white/10 flex items-center justify-center">
          <X class="w-4 h-4" />
        </button>
      </div>

      <div class="p-5 overflow-y-auto space-y-4">
        <template v-if="activeTab === 'import'">
          <div class="grid grid-cols-2 gap-3">
            <button
              @click="pickImportArchive"
              class="p-4 rounded-xl border border-dashed border-white/20 hover:border-[var(--era-accent)] bg-white/5 text-left transition"
            >
              <Upload class="w-5 h-5 mb-2" style="color: var(--era-accent);" />
              <div class="text-sm font-semibold">导入整合包压缩文件</div>
              <div class="text-xs text-[var(--era-muted)] mt-1">支持 PCL2 / Modrinth (.mrpack) / CurseForge / HMCL / MCBBS / Prism</div>
            </button>

            <button
              @click="pickExternalFolder"
              class="p-4 rounded-xl border border-dashed border-white/20 hover:border-[var(--era-accent)] bg-white/5 text-left transition"
            >
              <FolderOpen class="w-5 h-5 mb-2" style="color: var(--era-accent);" />
              <div class="text-sm font-semibold">一键零拷贝纳管本机目录</div>
              <div class="text-xs text-[var(--era-muted)] mt-1">直接挂载已有整合包目录（例如 D:\Games\波西米亚纪年），不重复占硬盘</div>
            </button>
          </div>

          <div v-if="inspected" class="p-4 rounded-xl bg-black/25 border border-white/10 space-y-3">
            <div class="flex items-center justify-between">
              <span class="text-xs px-2 py-0.5 rounded bg-white/10 font-mono">{{ inspected.format }}</span>
              <span class="text-xs text-[var(--era-muted)]">MC {{ inspected.mcVersion }} · {{ inspected.loaderType }} {{ inspected.loaderVersion || '' }}</span>
            </div>

            <div v-if="inspected.warnings?.length" class="p-3 rounded-lg bg-amber-500/15 border border-amber-500/30 text-amber-200 text-xs space-y-1">
              <div v-for="(w, i) in inspected.warnings" :key="i" class="flex items-start gap-1.5">
                <AlertTriangle class="w-4 h-4 shrink-0 mt-0.5" />
                <span>{{ w }}</span>
              </div>
            </div>

            <div class="space-y-1">
              <label class="text-xs text-[var(--era-muted)]">实例名称</label>
              <input
                v-model="customName"
                class="w-full bg-black/35 border border-white/10 rounded-lg px-3 py-2 text-sm outline-none focus:border-[var(--era-accent)]"
              />
            </div>

            <div class="text-xs text-[var(--era-muted)] flex gap-4">
              <span>内置文件：{{ inspected.overrideEntryCount }} 项</span>
              <span>在线模组：{{ inspected.remoteFiles?.length || 0 }} 个</span>
              <span>推荐内存：{{ inspected.recommendedMemoryMb }} MB</span>
            </div>

            <div v-if="importWarnings.length" class="p-3 rounded-lg bg-amber-500/15 border border-amber-500/35 text-amber-200 text-xs space-y-1">
              <div class="font-semibold">导入完成，但有以下提示：</div>
              <div v-for="(w, i) in importWarnings" :key="i">• {{ w }}</div>
              <button @click="emit('close')" class="mt-2 px-3 py-1 rounded-lg bg-white/15 hover:bg-white/25 text-white">我已知晓并关闭</button>
            </div>

            <button
              v-if="inspected.format !== 'ServerPackUnsupported' && inspected.format !== 'Unknown' && importWarnings.length === 0"
              @click="runImport"
              :disabled="busy"
              class="w-full py-2.5 rounded-xl accent-btn text-sm"
            >
              {{ busy ? '正在导入...' : '确认导入为新实例' }}
            </button>
          </div>
        </template>

        <template v-else>
          <div class="grid grid-cols-2 gap-3">
            <div>
              <label class="text-xs text-[var(--era-muted)]">导出名称</label>
              <input v-model="exportName" class="mt-1 w-full bg-black/30 border border-white/10 rounded-lg px-3 py-1.5 text-sm outline-none" />
            </div>
            <div>
              <label class="text-xs text-[var(--era-muted)]">版本号</label>
              <input v-model="exportVersion" class="mt-1 w-full bg-black/30 border border-white/10 rounded-lg px-3 py-1.5 text-sm outline-none" />
            </div>
          </div>

          <div class="space-y-2">
            <label class="text-xs text-[var(--era-muted)]">目标启动器格式</label>
            <div class="grid grid-cols-2 gap-2">
              <button
                v-for="fmt in exportFormats"
                :key="fmt.id"
                @click="exportFormat = fmt.id"
                class="p-3 rounded-xl border text-left transition"
                :class="exportFormat === fmt.id ? 'border-[var(--era-accent)] bg-white/10' : 'border-white/10 bg-white/5 hover:bg-white/8'"
              >
                <div class="text-xs font-semibold">{{ fmt.title }}</div>
                <div class="text-[11px] text-[var(--era-muted)] mt-1 leading-snug">{{ fmt.desc }}</div>
              </button>
            </div>
          </div>

          <div class="p-3 rounded-xl bg-emerald-500/10 border border-emerald-500/25 text-xs text-emerald-200 flex items-center gap-2">
            <ShieldCheck class="w-4 h-4 shrink-0" />
            <span>已自动开启隐私清洗：默认剔除账号缓存、Essential 凭据、日志、截图、本地存档与 DistantHorizons 巨型数据库。</span>
          </div>

          <div class="flex flex-col gap-2 text-xs">
            <label class="flex items-center gap-2 cursor-pointer">
              <input type="checkbox" v-model="includeSaves" />
              <span>同时打包演示存档（saves/）</span>
            </label>
            <label v-if="exportFormat === 'Pcl2OfflineEulaSafe'" class="flex items-center gap-2 cursor-pointer text-amber-300">
              <input type="checkbox" v-model="includeVanillaBackup" />
              <span>【高级 · 仅限个人断网归档】额外打包 Mojang 原版 assets/libraries（公开分享请勿勾选）</span>
            </label>
          </div>

          <div v-if="exportResult" class="p-3 rounded-xl bg-white/8 border border-white/10 text-xs space-y-1">
            <div class="font-semibold text-emerald-300">导出成功！</div>
            <div class="font-mono break-all opacity-90">{{ exportResult.outputZipPath }}</div>
            <div class="text-[var(--era-muted)]">
              文件数：{{ exportResult.includedOverrideFiles }} | 匹配在线模组：{{ exportResult.matchedRemoteMods }} | 自动清洗隐私文件：{{ exportResult.strippedPrivateFiles }} | 包体：{{ (exportResult.outputSizeBytes / 1048576).toFixed(2) }} MB
            </div>
          </div>

          <button @click="runExport" :disabled="busy" class="w-full py-2.5 rounded-xl accent-btn text-sm">
            {{ busy ? '正在打包导出...' : '选择保存路径并导出' }}
          </button>
        </template>
      </div>
    </div>
  </div>
</template>
