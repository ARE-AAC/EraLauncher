import { ref } from 'vue'
import { bridge } from '../api/bridge'
import type { TaskToast } from './models'
import type { CrashReport } from '../api/contracts'

export function useTaskState() {
  const localizationProgress = ref<TaskToast | null>(null)
  const packProgress = ref<TaskToast | null>(null)
  const shaderTarget = ref('')
  const taskProgress = ref<TaskToast | null>(null)
  const launchProgress = ref<{ stage: string; percent: number; detail?: string } | null>(null)
  const launchLogs = ref<string[]>([])
  const isLaunching = ref(false)
  const activeCrashReport = ref<CrashReport | null>(null)
  const browserState = ref({ open: false, visible: false, url: '', title: '' })
  const vaultRevision = ref(0)
  const notice = ref<{ type: 'info' | 'error' | 'success'; text: string } | null>(null)
  function showNotice(text: string, type: 'info' | 'error' | 'success' = 'info') {
    notice.value = { text, type }
    window.setTimeout(() => {
      if (notice.value?.text === text) notice.value = null
    }, 4500)
  }

  function subscribe() {
    bridge.on('task.progress', (tp) => {
      if (tp.job === 'pack') {
        packProgress.value = tp.percent >= 100 ? null : tp
        return
      }
      if (tp.job === 'i18n') {
        localizationProgress.value = tp.percent >= 100 ? null : tp
        return
      }
      taskProgress.value = tp.percent >= 100 ? null : tp
    })
    bridge.on('launch.progress', (lp) => {
      launchProgress.value = lp
      if (lp.percent >= 100) {
        window.setTimeout(() => { launchProgress.value = null }, 3500)
      }
    })
    bridge.on('launch.log', (e) => {
      launchLogs.value.push(e.line)
      if (launchLogs.value.length > 300) launchLogs.value.shift()
    })
    bridge.on('launch.crashed', (report) => {
      activeCrashReport.value = report
      showNotice(`检测到「${report.instanceName || '游戏'}」异常退出，已自动打开崩溃诊断`, 'error')
    })
    bridge.on('browser.state', (state) => {
      browserState.value = state
    })
    bridge.on('vault.changed', () => {
      vaultRevision.value++
    })
  }

  return {
    subscribe, packProgress, localizationProgress, taskProgress, launchLogs, launchProgress,
    shaderTarget, isLaunching, activeCrashReport, browserState, vaultRevision, notice, showNotice
  }
}
