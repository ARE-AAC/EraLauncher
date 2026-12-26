import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import { bridge } from '../api/bridge'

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

export const useAppStore = defineStore('app', () => {
  const nav = ref<'play' | 'instances' | 'discover' | 'news' | 'multiplayer' | 'shaders' | 'dlc' | 'settings'>('play')
  const discoverChannel = ref<'modpack' | 'mod' | 'shader' | 'resourcepack' | 'world' | 'skin'>('modpack')
  const config = ref<LauncherConfig>({
    themeMode: 'dark',
    mirrorSource: 'auto',
    defaultMemoryMb: 5120,
    autoTranslateShaders: true,
    translationEngine: 'hy-mt1.5-1.8b',
    customNewsRssUrls: []
  })
  const appInfo = ref({ name: 'Era Launcher', displayName: '纪元启动器', version: '0.1.0-m1', isPortable: true, dataRoot: '' })
  const instances = ref<EraInstance[]>([])
  const accounts = ref<AccountRecord[]>([])
  const activeSkinDataUrl = ref<string | null>(null)
  const taskProgress = ref<TaskToast | null>(null)
  const launchProgress = ref<{ stage: string; percent: number; detail?: string } | null>(null)
  const launchLogs = ref<string[]>([])
  const isLaunching = ref(false)
  const notice = ref<{ type: 'info' | 'error' | 'success'; text: string } | null>(null)

  const activeInstance = computed(() => {
    if (instances.value.length === 0) return null
    return instances.value.find((i) => i.id === config.value.activeInstanceId) ?? instances.value[0]
  })

  const activeAccount = computed(() => {
    if (accounts.value.length === 0) return null
    return accounts.value.find((a) => a.id === config.value.activeAccountId) ?? accounts.value[0]
  })

  const activeAccentColor = computed(() => activeInstance.value?.theme?.accentColor || '#D4A44C')

  function showNotice(text: string, type: 'info' | 'error' | 'success' = 'info') {
    notice.value = { text, type }
    window.setTimeout(() => {
      if (notice.value?.text === text) notice.value = null
    }, 4200)
  }

  function applyVisualTheme() {
    const html = document.documentElement
    const isLight = config.value.themeMode === 'light'
    html.classList.toggle('light', isLight)
    html.style.setProperty('--era-accent', activeAccentColor.value)
    if (bridge.isHostAvailable) {
      bridge.call('app.window', { action: isLight ? 'theme-light' : 'theme-dark' }).catch(() => {})
    }
  }

  function openDiscoverChannel(channel: 'modpack' | 'mod' | 'shader' | 'resourcepack' | 'world' | 'skin') {
    discoverChannel.value = channel
    nav.value = 'discover'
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

    try {
      const [info, cfg, insts, accs] = await Promise.all([
        bridge.call('app.info'),
        bridge.call<LauncherConfig>('config.get'),
        bridge.call<EraInstance[]>('instances.list'),
        bridge.call<AccountRecord[]>('accounts.list')
      ])

      appInfo.value = info
      config.value = cfg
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

  async function toggleThemeMode() {
    config.value.themeMode = config.value.themeMode === 'dark' ? 'light' : 'dark'
    await saveConfig()
  }

  async function launchActiveInstance() {
    if (!activeInstance.value) {
      showNotice('请先创建、导入或纳管一个整合包实例。', 'error')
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
    discoverChannel,
    config,
    appInfo,
    instances,
    accounts,
    activeInstance,
    activeAccount,
    activeAccentColor,
    activeSkinDataUrl,
    taskProgress,
    launchProgress,
    launchLogs,
    isLaunching,
    notice,
    init,
    saveConfig,
    reloadInstances,
    reloadAccounts,
    setActiveInstance,
    setActiveAccount,
    toggleThemeMode,
    openDiscoverChannel,
    refreshSkin,
    showNotice,
    launchActiveInstance
  }
})
