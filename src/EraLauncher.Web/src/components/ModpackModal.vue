<script setup lang="ts">
import { t } from '../i18n'
import type { PackInspection } from '../api/contracts'
import type { ExportResult } from '../api/contracts'
import { errorMessage } from '../api/bridge'
import { dialogApi } from '../api/app'
import { instancesApi, modpacksApi } from '../api/instances'
import { ref } from 'vue'
import { X, Upload, Download, ShieldCheck, AlertTriangle, FolderOpen } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'

const props = defineProps<{ mode: 'import' | 'export' }>()
const emit = defineEmits<{ (e: 'close'): void }>()
const store = useAppStore()

const activeTab = ref<'import' | 'export'>(props.mode)
const importPath = ref('')
const inspected = ref<PackInspection | null>(null)
const importWarnings = ref<string[]>([])
const customName = ref('')
const busy = ref(false)

const exportFormat = ref('UniversalOfflineZip')
const exportName = ref(store.activeInstance?.name || '我的整合包')
const exportVersion = ref('1.0.0')
const exportAuthor = ref(store.activeAccount?.username || 'EraUser')
const includeSaves = ref(false)
const includeVanillaBackup = ref(false)
const exportResult = ref<ExportResult | null>(null)

const exportFormats = [
  {
    id: 'UniversalOfflineZip',
    title: '全能通用整合包 (.zip · 强烈推荐)',
    desc: '单包同时内置 mcbbs.packmeta + manifest.json + 完整 Mod，拖进 PCL2 / HMCL / BakaXL / CurseForge / 浮星均可直接识别导入'
  },
  {
    id: 'Pcl2LiteImport',
    title: '全能轻量分享包 (.zip · 小体积)',
    desc: '同时兼容 PCL2 / HMCL / BakaXL，公共模组自动反查在线下载链接，适合大包轻量分发'
  },
  {
    id: 'ModrinthMrpack',
    title: 'Modrinth 标准包 (.mrpack)',
    desc: '生成 modrinth.index.json，原生兼容 Modrinth App / Prism / HMCL'
  },
  {
    id: 'Pcl2OfflineEulaSafe',
    title: 'PCL2 独立目录包 (.zip · EULA 合规)',
    desc: '按 .minecraft/versions/<名>/ 与 PCL/Setup.ini 结构打包，放入 PCL2 目录直接可见'
  },
  {
    id: 'PrismMultiMcZip',
    title: 'Prism / MultiMC 实例包 (.zip)',
    desc: '生成 mmc-pack.json + instance.cfg 完整实例'
  },
  {
    id: 'CurseForgeZip',
    title: 'CurseForge 标准包 (.zip)',
    desc: '纯 manifest.json + overrides 结构'
  }
]

async function pickImportArchive() {
  const res = await dialogApi.pickFile({
    title: t('dialog.pack'),
    filter: t('dialog.archives') + '|*.zip;*.mrpack|' + t('dialog.all') + '|*.*'
  })
  if (!res.path) return
  importPath.value = res.path
  await sniffSource()
}

async function pickExternalFolder() {
  const res = await dialogApi.pickFolder({
    title: t('dialog.root')
  })
  if (!res.path) return
  busy.value = true
  try {
    const inst = await instancesApi.adopt({ path: res.path })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(`已零拷贝纳管「${inst.name}」（${inst.modCount} 个 Mod）`, 'success')
    emit('close')
  } catch (e) {
    store.showNotice(errorMessage(e) || '纳管目录失败', 'error')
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
    inspected.value = await modpacksApi.inspect({ path: importPath.value })
    customName.value = inspected.value?.name || ''
  } catch (e) {
    store.showNotice(errorMessage(e) || '嗅探整合包失败', 'error')
  } finally {
    busy.value = false
  }
}

async function runImport() {
  if (!importPath.value) return
  busy.value = true
  importWarnings.value = []
  try {
    const res = await modpacksApi.import({
      path: importPath.value,
      customName: customName.value || undefined
    })
    await store.reloadInstances()
    await store.setActiveInstance(res.instance.id)
    if (res.warnings?.length) {
      importWarnings.value = res.warnings
      store.showNotice(`已导入「${res.instance.name}」，请查看下方提示`, 'info')
    } else {
      store.showNotice(`成功导入「${res.instance.name}」`, 'success')
      emit('close')
    }
  } catch (e) {
    store.showNotice(errorMessage(e) || '导入失败', 'error')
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
  const save = await dialogApi.saveFile({
    title: t('dialog.export'),
    defaultName: `${exportName.value}-${exportVersion.value}.${ext}`,
    filter: ext === 'mrpack' ? t('dialog.packModrinth') + '|*.mrpack' : t('dialog.packZip') + '|*.zip'
  })
  if (!save.path) return

  busy.value = true
  try {
    exportResult.value = await modpacksApi.export({
      instanceId: store.activeInstance.id,
      targetFormat: exportFormat.value,
      outputZipPath: save.path,
      packName: exportName.value,
      packVersion: exportVersion.value,
      author: exportAuthor.value,
      includeSaves: includeSaves.value,
      includeVanillaRuntimeForPersonalBackup: includeVanillaBackup.value
    })
    store.showNotice('整合包导出完成', 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '导出失败', 'error')
  } finally {
    busy.value = false
    store.taskProgress = null
  }
}
</script>

<template>
  <div class="fixed inset-0 z-50 bg-black/45 backdrop-blur-sm flex items-center justify-center p-6" @click="emit('close')">
    <div class="popover-panel w-full max-w-2xl max-h-[86vh] flex flex-col overflow-hidden" @click.stop>
      <div class="px-5 py-3.5 border-b flex items-center justify-between" style="border-color: var(--border-subtle);">
        <div class="flex gap-1.5">
          <button
            @click="activeTab = 'import'"
            class="px-3.5 py-1.5 rounded-full text-xs font-medium flex items-center gap-1.5 transition"
            :style="activeTab === 'import'
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >
            <Upload class="w-3.5 h-3.5" /> 全格式导入 / 纳管
          </button>
          <button
            @click="activeTab = 'export'"
            class="px-3.5 py-1.5 rounded-full text-xs font-medium flex items-center gap-1.5 transition"
            :style="activeTab === 'export'
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >
            <Download class="w-3.5 h-3.5" /> 导出整合包
          </button>
        </div>
        <button @click="emit('close')" class="btn-ghost p-1.5">
          <X class="w-4 h-4" />
        </button>
      </div>

      <div class="p-5 overflow-y-auto space-y-4">
        <template v-if="activeTab === 'import'">
          <div class="grid grid-cols-2 gap-3">
            <button
              @click="pickImportArchive"
              class="p-4 rounded-2xl border border-dashed text-left transition hover:border-[var(--accent)]"
              style="background: var(--bg-subtle); border-color: var(--border-strong);"
            >
              <Upload class="w-5 h-5 mb-2" style="color: var(--accent);" />
              <div class="text-xs font-semibold">导入整合包压缩文件</div>
              <div class="text-[11px] mt-1" style="color: var(--text-muted);">支持 PCL2 / Modrinth (.mrpack) / CurseForge / HMCL / MCBBS / Prism</div>
            </button>

            <button
              @click="pickExternalFolder"
              class="p-4 rounded-2xl border border-dashed text-left transition hover:border-[var(--accent)]"
              style="background: var(--bg-subtle); border-color: var(--border-strong);"
            >
              <FolderOpen class="w-5 h-5 mb-2" style="color: var(--accent);" />
              <div class="text-xs font-semibold">一键零拷贝纳管本机目录</div>
              <div class="text-[11px] mt-1" style="color: var(--text-muted);">直接挂载已有整合包或 .minecraft 目录，不重复占硬盘</div>
            </button>
          </div>

          <div v-if="inspected" class="p-4 rounded-2xl border space-y-3" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
            <div class="flex items-center justify-between">
              <span class="tag-badge font-mono">{{ inspected.format }}</span>
              <span class="text-xs" style="color: var(--text-muted);">MC {{ inspected.mcVersion }} · {{ inspected.loaderType }} {{ inspected.loaderVersion || '' }}</span>
            </div>

            <div v-if="inspected.warnings?.length" class="p-3 rounded-xl border text-xs space-y-1" style="background: rgba(245,158,11,0.08); border-color: rgba(245,158,11,0.3); color: #b45309;">
              <div v-for="(w, i) in inspected.warnings" :key="i" class="flex items-start gap-1.5">
                <AlertTriangle class="w-4 h-4 shrink-0 mt-0.5" />
                <span>{{ w }}</span>
              </div>
            </div>

            <div class="space-y-1">
              <label class="text-xs" style="color: var(--text-muted);">实例名称</label>
              <input v-model="customName" class="field-control w-full px-3.5 text-xs" />
            </div>

            <div class="text-xs flex gap-4" style="color: var(--text-muted);">
              <span>内置文件：{{ inspected.overrideEntryCount }} 项</span>
              <span>在线模组：{{ inspected.remoteFiles?.length || 0 }} 个</span>
              <span>推荐内存：{{ inspected.recommendedMemoryMb }} MB</span>
            </div>

            <div v-if="importWarnings.length" class="p-3 rounded-xl border text-xs space-y-1" style="background: rgba(245,158,11,0.08); border-color: rgba(245,158,11,0.3); color: #b45309;">
              <div class="font-semibold">导入完成，但有以下提示：</div>
              <div v-for="(w, i) in importWarnings" :key="i">· {{ w }}</div>
              <button @click="emit('close')" class="btn-secondary mt-2 px-3 py-1 text-xs">我已知晓并关闭</button>
            </div>

            <button
              v-if="inspected.format !== 'ServerPackUnsupported' && inspected.format !== 'Unknown' && importWarnings.length === 0"
              @click="runImport"
              :disabled="busy"
              class="btn-primary w-full py-2.5 text-xs"
            >
              {{ busy ? '正在导入...' : '确认导入为新实例' }}
            </button>
          </div>
        </template>

        <template v-else>
          <div class="grid grid-cols-2 gap-3">
            <div class="space-y-1">
              <label class="text-xs" style="color: var(--text-muted);">导出名称</label>
              <input v-model="exportName" class="field-control w-full px-3.5 text-xs" />
            </div>
            <div class="space-y-1">
              <label class="text-xs" style="color: var(--text-muted);">版本号</label>
              <input v-model="exportVersion" class="field-control w-full px-3.5 text-xs" />
            </div>
          </div>

          <div class="space-y-2">
            <label class="text-xs" style="color: var(--text-muted);">选择导出格式（默认「全能通用整合包」可同时被 PCL2 / HMCL / BakaXL / CurseForge 直接识别）</label>
            <div class="grid grid-cols-2 gap-2.5">
              <button
                v-for="fmt in exportFormats"
                :key="fmt.id"
                @click="exportFormat = fmt.id"
                class="p-3.5 rounded-2xl border text-left transition"
                :style="exportFormat === fmt.id
                  ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
                  : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
              >
                <div class="text-xs font-semibold">{{ fmt.title }}</div>
                <div class="text-[11px] mt-1 leading-snug" style="color: var(--text-muted);">{{ fmt.desc }}</div>
              </button>
            </div>
          </div>

          <div class="p-3 rounded-2xl border text-xs flex items-center gap-2" style="background: rgba(16,185,129,0.08); border-color: rgba(16,185,129,0.28); color: #059669;">
            <ShieldCheck class="w-4 h-4 shrink-0" />
            <span>已自动开启隐私清洗：默认剔除账号缓存、Essential 凭据、日志、截图、本地存档与 DistantHorizons 数据库。</span>
          </div>

          <div class="flex flex-col gap-2 text-xs">
            <label class="flex items-center gap-2 cursor-pointer">
              <input type="checkbox" v-model="includeSaves" />
              <span>同时打包演示存档（saves/）</span>
            </label>
            <label v-if="exportFormat === 'Pcl2OfflineEulaSafe'" class="flex items-center gap-2 cursor-pointer text-amber-600">
              <input type="checkbox" v-model="includeVanillaBackup" />
              <span>【高级 · 仅限个人断网归档】额外打包 Mojang 原版 assets/libraries（公开分享请勿勾选）</span>
            </label>
          </div>

          <div v-if="exportResult" class="p-3.5 rounded-2xl border text-xs space-y-1" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
            <div class="font-semibold text-emerald-600">导出成功</div>
            <div class="font-mono break-all">{{ exportResult.outputZipPath }}</div>
            <div style="color: var(--text-muted);">
              文件数：{{ exportResult.includedOverrideFiles }} | 匹配在线模组：{{ exportResult.matchedRemoteMods }} | 清洗隐私文件：{{ exportResult.strippedPrivateFiles }} | 包体：{{ (exportResult.outputSizeBytes / 1048576).toFixed(2) }} MB
            </div>
          </div>

          <button @click="runExport" :disabled="busy" class="btn-primary w-full py-2.5 text-xs">
            {{ busy ? '正在打包导出...' : '选择保存路径并导出' }}
          </button>
        </template>
      </div>
    </div>
  </div>
</template>
