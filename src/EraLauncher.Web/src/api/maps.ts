import { endpoint } from './bridge'

export const mapsApi = {
  featured: endpoint('maps.featured'),
  listInstalled: endpoint('maps.listInstalled'),
  importZip: endpoint('maps.importZip'),
  installFromUrl: endpoint('maps.installFromUrl'),
  backupWorld: endpoint('maps.backupWorld'),
}
