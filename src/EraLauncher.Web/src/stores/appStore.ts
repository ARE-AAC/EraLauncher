import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import { bridge } from '../api/bridge'

export type MainTab = 'play' | 'download' | 'multiplayer' | 'more' | 'settings'
export type DownloadChannel = 'vanilla' | 'mod' | 'modpack' | 'datapack' | 'resourcepack' | 'shader' | 'skin'
export type MoreSubTab = 'news' | 'instances' | 'shaders' | 'dlc'
export type ThemePresetId = 'paper' | 'graphite' | 'bohemia' | 'sage'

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
  customDataDir?: string
  mirrorSource: string
  defaultJavaPath?: string
  defaultMemoryMb: number
  microsoftClientId?: string
  autoTranslateShaders: boolean
  translationEngine: string
  activeInstanceId?: string
  activeAccountId?: string
  customNewsRssUrls: string[]
}

export interface TaskToast {
  stage: string
  percent: number
  detail?: string
}

export const THEME_PRESETS: { id: ThemePresetId; name: string; desc: string; bg: string; color: string; isDark: boolean }[] = [
  { id: 'paper', name: '纯净纸白', desc: '极简高对比浅色', bg: '#f6f7f9', color: '#2563eb', isDark: false },
  { id: 'graphite', name: '石墨深空', desc: '低疲劳专业深色', bg: '#0f1115', color: '#10b981', isDark: true },
  { id: 'bohemia', name: '波西米亚墨金', desc: '中世纪羊皮暗金', bg: '#12110f', color: '#c99a49', isDark: true },
  { id: 'sage', name: '青岚素白', desc: '柔和护眼青灰', bg: '#f4f7f5', color: '#0d9466', isDark: false }
]

function normalizeThemePreset(raw?: string): ThemePresetId {
  switch (raw) {
    case 'paper':
    case 'graphite':
    case 'bohemia':
    case 'sage':
      return raw
    case 'aurora':
      return 'graphite'
    case 'forest':
      return 'sage'
    default:
      return 'paper'
  }
}

export const useAppStore = defineStore('app', () => {
  const nav = ref<MainTab>('play')
  const downloadChannel = ref<DownloadChannel>('mod')
  const moreSubTab = ref<MoreSubTab>('news')

  const config = ref<LauncherConfig>({
    themeMode: 'light',
    themePreset: 'paper',
    mirrorSource: 'auto',
    defaultMemoryMb: 5120,
    autoTranslateShaders: true,
    translationEngine: 'hy-mt1.5-1.8b',
    customNewsRssUrls: []
  })
  const appInfo = ref({ name: 'Era Launcher', displayName: '纪元启动器', version: '0.3.0-m2', isPortable: false, dataRoot: '' })
  const instances = ref<EraInstance[]>([])
  const accounts = ref<AccountRecord[]>([])
  const officialReleaseVersions = ref<string[]>([])
  const activeSkinDataUrl = ref<string | null>(null)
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
    html.classList.remove('theme-paper', 'theme-graphite', 'theme-bohemia', 'theme-sage', 'theme-ocean', 'theme-aurora', 'theme-forest', 'theme-sakura', 'light')
    if (preset !== 'paper') {
      html.classList.add(`theme-${preset}`)
    }
    const meta = THEME_PRESETS.find((p) => p.id === preset) ?? THEME_PRESETS[0]
    if (bridge.isHostAvailable) {
      bridge.call('app.window', { action: meta.isDark ? 'theme-dark' : 'theme-light' }).catch(() => {})
    }
  }

  function openDownloadChannel(channel: DownloadChannel) {
    downloadChannel.value = channel
    nav.value = 'download'
  }

  function openMoreTab(sub: MoreSubTab) {
    moreSubTab.value = sub
    nav.value = 'more'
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

  async function init() {
    if (!bridge.isHostAvailable) {
      applyVisualTheme()
      return
    }

    bridge.on('task.progress', (tp) => {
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
      showNotice(`检测到「${report.instanceName || '游戏'}」异常退出，已自动生成崩溃诊断`, 'error')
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
      config.value = { ...cfg, themePreset: normalizedPreset, themeMode: presetMeta.isDark ? 'dark' : 'light' }
      instances.value = insts
      accounts.value = accs

      if (accounts.value.length === 0) {
        const defAcc = await bridge.call<AccountRecord>('accounts.addOffline', { username: 'BohemiaKnight' })
        accounts.value = [defAcc]
        config.value.activeAccountId = defAcc.id
        await saveConfig()
      }

      applyVisualTheme()
      await refreshSkin()
      // Non-blocking background sync of all 100+ official Minecraft versions for pickers
      loadOfficialVersions()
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
      showNotice('请先在左侧或下载页创建/纳管一个整合包实例。', 'error')
      return
    }
    if (!activeAccount.value) {
      showNotice('请先添加一个玩家账号。', 'error')
      return
    }
    isLaunching.value = true
    launchLogs.value = []
    try {
      await bridge.call('launch.start', {
        instanceId: activeInstance.value.id,
        accountId: activeAccount.value.id
      })
      showNotice(`已启动「${activeInstance.value.name}」`, 'success')
    } catch (e: any) {
      showNotice(e.message || '启动失败', 'error')
    } finally {
      isLaunching.value = false
    }
  }

  return {
    nav,
    downloadChannel,
    moreSubTab,
    config,
    appInfo,
    instances,
    accounts,
    officialReleaseVersions,
    activeInstance,
    activeAccount,
    activeSkinDataUrl,
    taskProgress,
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
    openMoreTab,
    refreshSkin,
    analyzeInstanceCrash,
    showNotice,
    launchActiveInstance
  }
})
