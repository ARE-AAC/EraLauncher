import { endpoint } from './bridge'

export const discoverApi = {
  installVersion: endpoint('discover.installVersion'),
  versions: endpoint('discover.versions'),
  search: endpoint('discover.search'),
  links: endpoint('discover.links'),
  installModpack: endpoint('discover.installModpack'),
  downloadResource: endpoint('discover.downloadResource'),
}
