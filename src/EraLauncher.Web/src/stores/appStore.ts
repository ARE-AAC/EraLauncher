import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import { bridge } from '../api/bridge'

export type MainTab = 'play' | 'shaders' | 'download' | 'multiplayer' | 'instances' | 'news' | 'settings'
export type DownloadChannel = 'vanilla' | 'mod' | 'modpack' | 'datapack' | 'resourcepack' | 'shader' | 'skin'
export type ThemePresetId = 'starlight' | 'midnight' | 'bohemia' | 'meadow'

export interface EraThemeConfig {
  backgroundImage?: string
  accentColor?: string
  surfaceTint?: string
  logoImage?: string
  tagline?: string
}

export interface EraInstance {
  id: string
  name: string
  mcVersion: string
  loaderType: 'Vanilla' | 'NeoForge' | 'Forge' | 'Fabric' | 'Quilt'
  loaderVersion?: string
  minecraftRootDir: string
  gameDir: string
  versionId?: string
  isExternalManaged: boolean
  memoryMb: number
  jvmArgs?: string
  javaPath?: string
  theme?: EraThemeConfig
  modCount: number
  shaderCount: number
  resourcePackCount: number
  dlcCount: number
  updateManifestUrl?: string | null
  packId?: string | null
  packVersion?: string | null
  dlcCatalogUrl?: string | null
}

export interface AccountRecord {
  id: string
  type: 'Microsoft' | 'AuthlibInjector' | 'Offline'
  username: string
  uuid: string
  authlibServerUrl?: string
  skinPath?: string
  skinUrl?: string
  skinModel: 'classic' | 'slim'
}

export interface LauncherConfig {
  themeMode: 'dark' | 'light'
  themePreset: ThemePresetId
  customHeroBackgroundPath?: string | null
  heroDimStrength: number
  showMascotGuide: boolean
  enableAnimations: boolean
  mirrorSource: 'bmclapi' | 'balanced' | 'official' | string
  downloadConcurrency: number
  downloadTimeoutSec: number
  autoInstallModDependencies: boolean
  skipExistingDependencies: boolean
  proxyUrl?: string | null
  customDataDir?: string | null
  autoSelectJava: boolean
  defaultJavaPath?: string | null
  memoryAllocationMode: 'auto' | 'manual' | string
  defaultMemoryMb: number
  minMemoryMb: number
  gameWindowWidth: number
  gameWindowHeight: number
  startFullscreen: boolean
  customWindowTitle?: string | null
  versionIsolationMode: 'all' | 'modded' | 'none' | string
  launcherActionAfterLaunch: 'keep' | 'minimize' | 'hide' | string
  gameProcessPriority: 'High' | 'AboveNormal' | 'Normal' | 'BelowNormal' | string
  gcPreset: 'g1gc' | 'zgc' | 'shenandoah' | 'none' | string
  globalJvmArgs?: string | null
  skipAssetVerification: boolean
  autoOpenCrashAnalyzer: boolean
  redactCrashReports: boolean
  shutdownTerracottaOnExit: boolean
  autoCheckUpdates: boolean
  updateRepository: string
  featuredPacksUrl?: string | null
  microsoftClientId?: string | null
  autoTranslateShaders: boolean
  translationEngine: string
  translationModelPath?: string | null
  translationServerPath?: string | null
  activeInstanceId?: string | null
  activeAccountId?: string | null
  customNewsRssUrls: string[]
}

export interface TaskToast {
  stage: string
  percent: number
  detail?: string
}

export const THEME_PRESETS: { id: ThemePresetId; name: string; desc: string; bg: string; color: string; isDark: boolean }[] = [
  { id: 'starlight', name: '星光晨露', desc: '柔雾紫韵 · 浅色通透', bg: '#f3f4fa', color: '#6366f1', isDark: false },
  { id: 'midnight', name: '星夜极光', desc: '深空星云 · 沉浸暗夜', bg: '#0c0f1a', color: '#818cf8', isDark: true },
  { id: 'bohemia', name: '波西米亚琥珀', desc: '暮色烛火 · 典雅暖金', bg: '#13100d', color: '#dba64b', isDark: true },
  { id: 'meadow', name: '林间微风', desc: '青岚晨雾 · 清新护眼', bg: '#f1f7f4', color: '#10b981', isDark: false }
]

function normalizeThemePreset(raw?: string): ThemePresetId {
  switch (raw) {
    case 'starlight':
    case 'midnight':
    case 'bohemia':
    case 'meadow':
      return raw
    case 'graphite':
    case 'aurora':
      return 'midnight'
    case 'sage':
    case 'forest':
      return 'meadow'
    default:
      return 'starlight'
  }
}

export const useAppStore = defineStore('app', () => {
  const nav = ref<MainTab>('play')
  const downloadChannel = ref<DownloadChannel>('mod')

  const config = ref<LauncherConfig>({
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
    shutdownTerracottaOnExit: true,
    autoCheckUpdates: true,
    updateRepository: 'ARE-AAC/EraLauncher',
    featuredPacksUrl: 'https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json',
    autoTranslateShaders: true,
    translationEngine: 'hy-mt1.5-1.8b',
    customNewsRssUrls: []
  })
  const appInfo = ref({ name: 'Era Launcher', displayName: '纪元启动器', version: '0.5.2', isPortable: false, dataRoot: '' })
  const updateInfo = ref<any | null>(null)
  const checkingUpdate = ref(false)
  const applyingUpdate = ref(false)
  const instances = ref<EraInstance[]>([])
  const accounts = ref<AccountRecord[]>([])
  const officialReleaseVersions = ref<string[]>([])
  const activeSkinDataUrl = ref<string | null>(null)
  const customHeroDataUrl = ref<string | null>(null)
  const localizationProgress = ref<TaskToast | null>(null)
  const packProgress = ref<TaskToast | null>(null)
  const shaderTarget = ref('')
  const taskProgress = ref<TaskToast | null>(null)
  const launchProgress = ref<{ stage: string; percent: number; detail?: string } | null>(null)
  const launchLogs = ref<string[]>([])
  const isLaunching = ref(false)
  const activeCrashReport = ref<any | null>(null)
  const notice = ref<{ type: 'info' | 'error' | 'success'; text: string } | null>(null)

  const activeInstance = computed(() => {
    if (instances.value.length === 0) return null
    return instances.value.find((i) => i.id === config.value.activeInstanceId) ?? instances.value[0]
  })

  const activeAccount = computed(() => {
    if (accounts.value.length === 0) return null
    return accounts.value.find((a) => a.id === config.value.activeAccountId) ?? accounts.value[0]
  })

  function showNotice(text: string, type: 'info' | 'error' | 'success' = 'info') {
    notice.value = { text, type }
    window.setTimeout(() => {
      if (notice.value?.text === text) notice.value = null
    }, 4500)
  }

  function applyVisualTheme() {
    const html = document.documentElement
    const preset = normalizeThemePreset(config.value.themePreset)
    html.classList.remove(
      'theme-starlight', 'theme-midnight', 'theme-bohemia', 'theme-meadow',
      'theme-paper', 'theme-graphite', 'theme-sage', 'theme-ocean', 'theme-aurora', 'theme-forest', 'theme-sakura', 'light'
    )
    if (preset !== 'starlight') {
      html.classList.add(`theme-${preset}`)
    }
    html.classList.toggle('reduce-motion', !config.value.enableAnimations)
    const meta = THEME_PRESETS.find((p) => p.id === preset) ?? THEME_PRESETS[0]
    if (bridge.isHostAvailable) {
      bridge.call('app.window', { action: meta.isDark ? 'theme-dark' : 'theme-light' }).catch(() => {})
    }
  }

  function openDownloadChannel(channel: DownloadChannel) {
    downloadChannel.value = channel
    nav.value = 'download'
  }

  async function setThemePreset(preset: ThemePresetId) {
    const meta = THEME_PRESETS.find((p) => p.id === preset) ?? THEME_PRESETS[0]
    config.value.themePreset = preset
    config.value.themeMode = meta.isDark ? 'dark' : 'light'
    await saveConfig()
  }

  async function refreshSkin() {
    const acc = activeAccount.value
    if (!acc || !bridge.isHostAvailable) {
      activeSkinDataUrl.value = null
      return
    }
    try {
      const res = await bridge.call<{ dataUrl: string | null }>('skins.getDataUrl', { accountId: acc.id })
      activeSkinDataUrl.value = res.dataUrl
    } catch {
      activeSkinDataUrl.value = acc.skinUrl ?? null
    }
  }

  async function refreshCustomHero() {
    if (!bridge.isHostAvailable) return
    try {
      const res = await bridge.call<{ dataUrl: string | null }>('app.getCustomHeroUrl')
      customHeroDataUrl.value = res.dataUrl
    } catch {
      customHeroDataUrl.value = null
    }
  }

  async function loadOfficialVersions() {
    if (!bridge.isHostAvailable) return
    try {
      const manifest = await bridge.call<any>('discover.versions', { forceRefresh: false })
      if (Array.isArray(manifest?.releases)) {
        officialReleaseVersions.value = manifest.releases.map((r: any) => String(r.id))
      }
    } catch {}
  }

  async function analyzeInstanceCrash(instanceId?: string) {
    const targetId = instanceId || activeInstance.value?.id
    if (!targetId) {
      showNotice('请先选择一个游戏实例再进行崩溃诊断', 'error')
      return
    }
    try {
      const report = await bridge.call<any>('crash.analyze', { instanceId: targetId })
      activeCrashReport.value = report
    } catch (e: any) {
      showNotice(e.message || '读取崩溃日志失败', 'error')
    }
  }

  async function checkForUpdates(silent = false) {
    if (!bridge.isHostAvailable) return
    checkingUpdate.value = true
    try {
      const res = await bridge.call<any>('update.check', { repository: config.value.updateRepository })
      updateInfo.value = res
      if (!silent) {
        if (res.hasUpdate) showNotice(`发现新版本 v${res.latestVersion}，可在设置中一键热更新`, 'success')
        else showNotice(`当前 v${res.currentVersion} 已是最新版本`, 'info')
      }
    } catch (e: any) {
      if (!silent) showNotice(e.message || '检查更新失败', 'error')
    } finally {
      checkingUpdate.value = false
    }
  }

  async function applyAvailableUpdate() {
    if (!updateInfo.value?.hasUpdate) return
    applyingUpdate.value = true
    try {
      await bridge.call('update.apply', updateInfo.value)
    } catch (e: any) {
      showNotice(e.message || '下载或应用更新失败', 'error')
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

    try {
      const [info, cfg, insts, accs] = await Promise.all([
        bridge.call('app.info'),
        bridge.call<LauncherConfig>('config.get'),
        bridge.call<EraInstance[]>('instances.list'),
        bridge.call<AccountRecord[]>('accounts.list')
      ])

      appInfo.value = info
      const normalizedPreset = normalizeThemePreset(cfg.themePreset)
      const presetMeta = THEME_PRESETS.find((p) => p.id === normalizedPreset) ?? THEME_PRESETS[0]
      config.value = {
        ...config.value,
        ...cfg,
        themePreset: normalizedPreset,
        themeMode: presetMeta.isDark ? 'dark' : 'light',
        mirrorSource: !cfg.mirrorSource || cfg.mirrorSource === 'auto' ? 'bmclapi' : cfg.mirrorSource
      }
      instances.value = insts
      accounts.value = accs

      if (accounts.value.length === 0) {
        const defAcc = await bridge.call<AccountRecord>('accounts.addOffline', { username: 'EraPlayer' })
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
    } catch (e: any) {
      showNotice(`初始化启动器数据失败：${e.message || '未知错误'}`, 'error')
      applyVisualTheme()
    }
  }

  async function saveConfig() {
    applyVisualTheme()
    if (!bridge.isHostAvailable) return
    config.value = await bridge.call<LauncherConfig>('config.save', config.value)
  }

  async function reloadInstances() {
    if (!bridge.isHostAvailable) return
    instances.value = await bridge.call<EraInstance[]>('instances.list')
    applyVisualTheme()
  }

  async function reloadAccounts() {
    if (!bridge.isHostAvailable) return
    accounts.value = await bridge.call<AccountRecord[]>('accounts.list')
    await refreshSkin()
  }

  async function setActiveInstance(id: string) {
    config.value.activeInstanceId = id
    await saveConfig()
  }

  async function setActiveAccount(id: string) {
    config.value.activeAccountId = id
    await saveConfig()
    await refreshSkin()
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
      await bridge.call('launch.start', {
        instanceId: activeInstance.value.id,
        accountId: activeAccount.value.id
      })
      showNotice(`正在唤醒「${activeInstance.value.name}」`, 'success')
    } catch (e: any) {
      showNotice(e.message || '启动失败', 'error')
    } finally {
      isLaunching.value = false
    }
  }

  return {
    nav,
    downloadChannel,
    config,
    appInfo,
    updateInfo,
    checkingUpdate,
    applyingUpdate,
    instances,
    accounts,
    officialReleaseVersions,
    activeInstance,
    activeAccount,
    activeSkinDataUrl,
    customHeroDataUrl,
    taskProgress,
    localizationProgress,
    shaderTarget,
    packProgress,
    launchProgress,
    launchLogs,
    isLaunching,
    activeCrashReport,
    notice,
    init,
    saveConfig,
    reloadInstances,
    reloadAccounts,
    setActiveInstance,
    setActiveAccount,
    setThemePreset,
    openDownloadChannel,
    refreshSkin,
    refreshCustomHero,
    analyzeInstanceCrash,
    checkForUpdates,
    applyAvailableUpdate,
    showNotice,
    launchActiveInstance
  }
})
