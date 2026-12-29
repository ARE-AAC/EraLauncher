import { endpoint } from './bridge'

export const appApi = {
  info: endpoint('app.info'),
  window: endpoint('app.window'),
  openExternalUrl: endpoint('app.openExternalUrl'),
  browser: endpoint('app.browser'),
  openDataDir: endpoint('app.openDataDir'),
  clearCache: endpoint('app.clearCache'),
  storageOverview: endpoint('app.storageOverview'),
  storageCleanup: endpoint('app.storageCleanup'),
  getSystemMemory: endpoint('app.getSystemMemory'),
  getCustomHeroUrl: endpoint('app.getCustomHeroUrl'),
  setCustomHero: endpoint('app.setCustomHero'),
  clearCustomHero: endpoint('app.clearCustomHero'),
}

export const configApi = {
  get: endpoint('config.get'),
  save: endpoint('config.save'),
}

export const dialogApi = {
  pickFile: endpoint('dialog.pickFile'),
  pickFolder: endpoint('dialog.pickFolder'),
  saveFile: endpoint('dialog.saveFile'),
}

export const updateApi = {
  check: endpoint('update.check'),
  apply: endpoint('update.apply'),
}
