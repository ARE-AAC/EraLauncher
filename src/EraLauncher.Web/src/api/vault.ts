import { endpoint } from './bridge'

export const vaultApi = {
  list: endpoint('vault.list'),
  summary: endpoint('vault.summary'),
  importLocal: endpoint('vault.importLocal'),
  downloadResource: endpoint('vault.downloadResource'),
  installToInstance: endpoint('vault.installToInstance'),
  installModpack: endpoint('vault.installModpack'),
  delete: endpoint('vault.delete'),
  openFolder: endpoint('vault.openFolder')
}
