import { errorMessage } from '../api/bridge'
import { appApi, configApi, updateApi } from '../api/app'
import { instancesApi, launchApi, crashApi } from '../api/instances'
import { accountsApi } from '../api/accounts'
import { defineStore } from 'pinia'
import { ref, watch } from 'vue'
import { bridge } from '../api/bridge'

import type { MainTab, DownloadChannel, LauncherConfig } from './models'
import type { UpdateInfo } from '../api/contracts'
import { applyLocale } from '../i18n'
import { useTaskState } from './taskStore'
import { useThemeState, THEME_PRESETS, normalizeThemePreset } from './themeStore'
import { useInstanceState } from './instanceStore'
export * from './models'
export { THEME_PRESETS } from './themeStore'

export const useAppStore = defineStore('app', () => {
  const nav = ref<MainTab>('play')
  const downloadChannel = ref<DownloadChannel>('mod')

  const config = ref<LauncherConfig>({
    uiLanguage: 'zh-CN',
    themeMode: 'light',
    themePreset: 'starlight',
    customHeroBackgroundPath: null,
    heroDimStrength: 55,
    showMascotGuide: true,
    enableAnimations: true,
    mirrorSource: 'bmclapi',
    downloadConcurrency: 16,
    downloadTimeoutSec: 30,
    autoInstallModDependencies: true,
    skipExistingDependencies: true,
    proxyUrl: null,
    autoSelectJava: true,
    memoryAllocationMode: 'auto',
    defaultMemoryMb: 5120,
    minMemoryMb: 1024,
    gameWindowWidth: 1280,
    gameWindowHeight: 720,
    startFullscreen: false,
    versionIsolationMode: 'all',
    launcherActionAfterLaunch: 'keep',
    gameProcessPriority: 'Normal',
    gcPreset: 'g1gc',
    globalJvmArgs: null,
    skipAssetVerification: false,
    autoOpenCrashAnalyzer: true,
    redactCrashReports: true,
    shutdownTerracottaOnExit: true, closeToTray: false,
    autoCheckUpdates: true,
    updateRepository: 'ARE-AAC/EraLauncher',
    featuredMapsUrl: 'https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-maps.json',
    featuredPacksUrl: 'https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json',
    autoTranslateShaders: true,
    translationEngine: 'hy-mt1.5-1.8b',
    customNewsRssUrls: []
  })
  const appInfo = ref({ name: 'StarEra Launcher', displayName: '浮星启动器', version: '0.8.6', isPortable: false, dataRoot: '' })
  const updateInfo = ref<UpdateInfo | null>(null)
  const checkingUpdate = ref(false)
  const applyingUpdate = ref(false)

  const { customHeroDataUrl, applyVisualTheme, setThemePreset, refreshCustomHero } = useThemeState(config, saveConfig)
  const {
    instances, accounts, activeInstance, activeAccount, activeSkinDataUrl, refreshSkin, officialReleaseVersions,
    loadOfficialVersions, reloadInstances, reloadAccounts, setActiveInstance, setActiveAccount
  } = useInstanceState(config, saveConfig, applyVisualTheme)
  const {
    subscribe, packProgress, localizationProgress, taskProgress, launchLogs, launchProgress,
    shaderTarget, isLaunching, activeCrashReport, browserState, notice, showNotice
  } = useTaskState()

  watch(nav, (next) => {
    if (!bridge.isHostAvailable) return
    if (next === 'browser' && browserState.value.open) appApi.browser({ action: 'show' }).catch(() => {})
    else if (browserState.value.visible) appApi.browser({ action: 'hide' }).catch(() => {})
  })
  watch(() => browserState.value.visible, (vis) => { if (vis) nav.value = 'browser' })

  function openDownloadChannel(channel: DownloadChannel) {
    downloadChannel.value = channel
    nav.value = 'download'
  }

  async function analyzeInstanceCrash(instanceId?: string) {
    const targetId = instanceId || activeInstance.value?.id
    if (!targetId) {
      showNotice('请先选择一个游戏实例再进行崩溃诊断', 'error')
      return
    }
    try {
      const report = await crashApi.analyze({ instanceId: targetId })
      activeCrashReport.value = report
    } catch (e) {
      showNotice(errorMessage(e) || '读取崩溃日志失败', 'error')
    }
  }

  async function checkForUpdates(silent = false) {
    if (!bridge.isHostAvailable) return
    checkingUpdate.value = true
    try {
      const res = await updateApi.check({ repository: config.value.updateRepository })
      updateInfo.value = res
      if (!silent) {
        if (res.hasUpdate) showNotice(`发现新版本 v${res.latestVersion}，可在设置中一键热更新`, 'success')
        else showNotice(`当前 v${res.currentVersion} 已是最新版本`, 'info')
      }
    } catch (e) {
      if (!silent) showNotice(errorMessage(e) || '检查更新失败', 'error')
    } finally {
      checkingUpdate.value = false
    }
  }

  async function applyAvailableUpdate() {
    if (!updateInfo.value?.hasUpdate) return
    applyingUpdate.value = true
    try {
      await updateApi.apply(updateInfo.value)
    } catch (e) {
      showNotice(errorMessage(e) || '下载或应用更新失败', 'error')
    } finally {
      applyingUpdate.value = false
      taskProgress.value = null
    }
  }

  async function init() {
    if (!bridge.isHostAvailable) {
      applyVisualTheme()
      return
    }

    subscribe()

    try {
      const [info, cfg, insts, accs] = await Promise.all([
        appApi.info(),
        configApi.get(),
        instancesApi.list(),
        accountsApi.list()
      ])

      appInfo.value = info
      const normalizedPreset = normalizeThemePreset(cfg.themePreset)
      const presetMeta = THEME_PRESETS.find((p) => p.id === normalizedPreset) ?? THEME_PRESETS[0]
      config.value = {
        ...config.value,
        ...cfg,
        uiLanguage: applyLocale(cfg.uiLanguage),
        themePreset: normalizedPreset,
        themeMode: presetMeta.isDark ? 'dark' : 'light',
        mirrorSource: !cfg.mirrorSource || cfg.mirrorSource === 'auto' ? 'bmclapi' : cfg.mirrorSource
      }
      instances.value = insts
      accounts.value = accs

      if (accounts.value.length === 0) {
        const defAcc = await accountsApi.addOffline({ username: 'EraPlayer' })
        accounts.value = [defAcc]
        config.value.activeAccountId = defAcc.id
        await saveConfig()
      }

      applyVisualTheme()
      await Promise.all([refreshSkin(), refreshCustomHero()])
      loadOfficialVersions()
      if (config.value.autoCheckUpdates !== false) {
        checkForUpdates(true)
      }
    } catch (e) {
      showNotice(`初始化启动器数据失败：${errorMessage(e) || '未知错误'}`, 'error')
      applyVisualTheme()
    }
  }

  async function saveConfig() {
    config.value.uiLanguage = applyLocale(config.value.uiLanguage)
    applyVisualTheme()
    if (!bridge.isHostAvailable) return
    config.value = await configApi.save(config.value)
  }

  async function launchActiveInstance() {
    if (!activeInstance.value) {
      showNotice('请先创建或纳管一个游戏实例再启动', 'error')
      return
    }
    if (!activeAccount.value) {
      showNotice('请先添加一个玩家账号', 'error')
      return
    }
    isLaunching.value = true
    launchLogs.value = []
    try {
      await launchApi.start({
        instanceId: activeInstance.value.id,
        accountId: activeAccount.value.id
      })
      showNotice(`正在唤醒「${activeInstance.value.name}」`, 'success')
    } catch (e) {
      showNotice(errorMessage(e) || '启动失败', 'error')
    } finally {
      isLaunching.value = false
    }
  }

  return {
    nav, downloadChannel, config, appInfo, updateInfo, checkingUpdate, applyingUpdate, instances, accounts,
    officialReleaseVersions, activeInstance, activeAccount, activeSkinDataUrl, customHeroDataUrl,
    taskProgress, localizationProgress, shaderTarget, packProgress, launchProgress, launchLogs, isLaunching,
    activeCrashReport, browserState, notice, init, saveConfig, reloadInstances, reloadAccounts, setActiveInstance,
    setActiveAccount, setThemePreset, openDownloadChannel, refreshSkin, refreshCustomHero,
    analyzeInstanceCrash, checkForUpdates, applyAvailableUpdate, showNotice, launchActiveInstance
  }
})
