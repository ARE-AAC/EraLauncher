import { ref } from 'vue'
import { bridge, errorMessage } from '../api/bridge'
import { packUpdateApi, type UpdatePlan } from '../api/packs'
import type { TaskToast } from './models'
import type { CrashReport } from '../api/contracts'

export function useTaskState() {
  const localizationProgress = ref<TaskToast | null>(null)
  const packProgress = ref<TaskToast | null>(null)
  const packUpdatingInstanceId = ref<string | null>(null)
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

  function startBackgroundPackUpdate(plan: UpdatePlan, reloadInstances: () => Promise<void>, onUpdated?: () => void): boolean {
    if (packUpdatingInstanceId.value || packProgress.value) {
      showNotice('已有整合包更新正在后台运行，请稍候完成后再试', 'info')
      return false
    }
    packUpdatingInstanceId.value = plan.instanceId
    packProgress.value = { stage: '后台更新整合包', percent: 1, detail: `${plan.name} · ${plan.version}` }
    showNotice(`已转入后台更新「${plan.name}」至 ${plan.version}，期间可正常使用其他功能`, 'info')
    void (async () => {
      try {
        await packUpdateApi.apply({ instanceId: plan.instanceId, fingerprint: plan.fingerprint })
        await reloadInstances()
        onUpdated?.()
        showNotice(`整合包「${plan.name}」已更新至 ${plan.version}`, 'success')
      } catch (e) {
        const msg = errorMessage(e)
        if (/取消|cancel/i.test(msg)) showNotice('已取消整合包后台更新', 'info')
        else showNotice(`整合包更新失败：${msg}`, 'error')
      } finally {
        packUpdatingInstanceId.value = null
        packProgress.value = null
      }
    })()
    return true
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
    subscribe, packProgress, packUpdatingInstanceId, startBackgroundPackUpdate, localizationProgress, taskProgress, launchLogs, launchProgress,
    shaderTarget, isLaunching, activeCrashReport, browserState, vaultRevision, notice, showNotice
  }
}
