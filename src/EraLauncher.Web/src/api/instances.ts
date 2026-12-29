import { endpoint } from './bridge'

export const instancesApi = {
  list: endpoint('instances.list'),
  create: endpoint('instances.create'),
  update: endpoint('instances.update'),
  adopt: endpoint('instances.adopt'),
  delete: endpoint('instances.delete'),
  inspectStorage: endpoint('instances.inspectStorage'),
  uninstall: endpoint('instances.uninstall'),
  contentList: endpoint('instances.contentList'),
  inspectMod: endpoint('instances.inspectMod'),
  contentToggle: endpoint('instances.contentToggle'),
  contentDelete: endpoint('instances.contentDelete'),
  openFolder: endpoint('instances.openFolder'),
}

export const javaApi = {
  scan: endpoint('java.scan'),
  download: endpoint('java.download'),
}

export const launchApi = {
  start: endpoint('launch.start'),
  stop: endpoint('launch.stop'),
}

export const crashApi = {
  analyze: endpoint('crash.analyze'),
  exportZip: endpoint('crash.exportZip'),
}

export const modpacksApi = {
  inspect: endpoint('modpacks.inspect'),
  import: endpoint('modpacks.import'),
  export: endpoint('modpacks.export'),
}
