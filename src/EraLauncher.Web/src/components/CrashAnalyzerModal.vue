<script setup lang="ts">
import { t } from '../i18n'
import type { CrashReport } from '../api/contracts'
import { errorMessage } from '../api/bridge'
import { dialogApi } from '../api/app'
import { instancesApi, crashApi } from '../api/instances'
import { ref } from 'vue'
import { X, AlertTriangle, FileArchive, Copy, Check, FolderOpen } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'

const props = defineProps<{ report: CrashReport }>()
const emit = defineEmits<{ (e: 'close'): void }>()
const store = useAppStore()

const exporting = ref(false)
const exportedPath = ref('')
const copied = ref(false)

async function exportCrashZip() {
  const now = new Date()
  const stamp = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}_${String(now.getHours()).padStart(2, '0')}.${String(now.getMinutes()).padStart(2, '0')}.${String(now.getSeconds()).padStart(2, '0')}`
  const save = await dialogApi.saveFile({
    title: t('dialog.report'),
    defaultName: t('dialog.reportName') + '-' + stamp + '.zip',
    filter: t('dialog.reportZip') + '|*.zip'
  })
  if (!save.path) return

  exporting.value = true
  try {
    const res = await crashApi.exportZip({
      instanceId: props.report.instanceId,
      outputPath: save.path,
      exitCode: props.report.exitCode
    })
    exportedPath.value = res.savedPath
    store.showNotice('错误报告包已导出（已自动脱敏账号凭据）', 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '导出错误报告失败', 'error')
  } finally {
    exporting.value = false
  }
}

async function copyExcerpt() {
  try {
    await navigator.clipboard.writeText(`${props.report.summary}\n\n${props.report.excerpt}`)
    copied.value = true
    window.setTimeout(() => { copied.value = false }, 2000)
  } catch {}
}

async function openInstanceFolder() {
  await instancesApi.openFolder({ id: props.report.instanceId }).catch(() => {})
}
</script>

<template>
  <div class="fixed inset-0 z-50 bg-black/45 backdrop-blur-[2px] flex items-center justify-center p-6" @click="emit('close')">
    <div class="popover-panel w-full max-w-2xl max-h-[84vh] flex flex-col overflow-hidden" @click.stop>
      <div class="px-5 py-3.5 border-b flex items-center justify-between" style="border-color: var(--border-subtle);">
        <div class="flex items-center gap-2.5">
          <div class="w-7 h-7 rounded-md bg-rose-500/12 text-rose-600 flex items-center justify-center">
            <AlertTriangle class="w-4 h-4" />
          </div>
          <div>
            <div class="font-semibold text-sm">游戏崩溃诊断 · {{ report.instanceName }}</div>
            <div class="text-[11px]" style="color: var(--text-muted);">
              退出码：{{ report.exitCode ?? '手动分析' }} · 自动定位最新 crash-report 与 latest.log
            </div>
          </div>
        </div>
        <button @click="emit('close')" class="btn-ghost p-1.5"><X class="w-4 h-4" /></button>
      </div>

      <div class="p-5 overflow-y-auto space-y-4">
        <div class="space-y-2.5">
          <div
            v-for="(cause, idx) in report.causes"
            :key="idx"
            class="p-3.5 rounded-lg border space-y-1"
            :style="cause.severity === 'critical'
              ? { background: 'rgba(239,68,68,0.06)', borderColor: 'rgba(239,68,68,0.28)' }
              : cause.severity === 'warning'
                ? { background: 'rgba(245,158,11,0.07)', borderColor: 'rgba(245,158,11,0.30)' }
                : { background: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }"
          >
            <div class="font-semibold text-xs">{{ cause.title }}</div>
            <div class="text-xs" style="color: var(--text-secondary);">{{ cause.detail }}</div>
            <div class="text-xs font-medium pt-0.5" style="color: var(--accent);">建议：{{ cause.suggestion }}</div>
          </div>
        </div>

        <div v-if="report.suspectedMods?.length" class="space-y-1.5">
          <div class="text-[11px] font-semibold" style="color: var(--text-muted);">日志中提及的疑似关联模组</div>
          <div class="flex flex-wrap gap-1.5">
            <span v-for="m in report.suspectedMods" :key="m" class="tag-badge font-mono">{{ m }}</span>
          </div>
        </div>

        <div class="space-y-1.5">
          <div class="flex items-center justify-between">
            <span class="text-[11px] font-semibold" style="color: var(--text-muted);">关键报错堆栈节选（已自动脱敏）</span>
            <button @click="copyExcerpt" class="btn-ghost px-2 py-0.5 text-[11px] flex items-center gap-1">
              <Check v-if="copied" class="w-3 h-3 text-emerald-600" />
              <Copy v-else class="w-3 h-3" />
              <span>{{ copied ? '已复制' : '复制摘要' }}</span>
            </button>
          </div>
          <pre
            class="p-3 rounded-lg text-[11px] font-mono overflow-x-auto max-h-48 leading-relaxed border select-text"
            style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);"
          >{{ report.excerpt || '暂无日志内容。' }}</pre>
        </div>

        <div v-if="exportedPath" class="p-3 rounded-lg border text-xs font-mono break-all" style="background: rgba(16,185,129,0.08); border-color: rgba(16,185,129,0.3); color: #059669;">
          已导出至：{{ exportedPath }}
        </div>
      </div>

      <div class="px-5 py-3 border-t flex items-center justify-between" style="border-color: var(--border-subtle); background: var(--bg-subtle);">
        <button @click="openInstanceFolder" class="btn-secondary px-3 py-1.5 text-xs flex items-center gap-1.5">
          <FolderOpen class="w-3.5 h-3.5" /> 打开游戏目录
        </button>
        <div class="flex items-center gap-2">
          <button @click="exportCrashZip" :disabled="exporting" class="btn-primary px-4 py-1.5 text-xs flex items-center gap-1.5">
            <FileArchive class="w-3.5 h-3.5" />
            <span>{{ exporting ? '正在打包...' : '一键导出错误报告 (.zip)' }}</span>
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
