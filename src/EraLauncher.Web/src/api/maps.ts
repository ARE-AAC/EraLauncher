import { endpoint } from './bridge'

export const mapsApi = {
  featured: endpoint('maps.featured'),
  searchOnline: endpoint('maps.searchOnline'),
  onlineFiles: endpoint('maps.onlineFiles'),
  listInstalled: endpoint('maps.listInstalled'),
  importZip: endpoint('maps.importZip'),
  installFromUrl: endpoint('maps.installFromUrl'),
  backupWorld: endpoint('maps.backupWorld'),
}
