import { endpoint } from './bridge'

export const accountsApi = {
  list: endpoint('accounts.list'),
  addOffline: endpoint('accounts.addOffline'),
  loginMicrosoft: endpoint('accounts.loginMicrosoft'),
  loginAuthlib: endpoint('accounts.loginAuthlib'),
  remove: endpoint('accounts.remove'),
}

export const skinsApi = {
  setModel: endpoint('skins.setModel'),
  getDataUrl: endpoint('skins.getDataUrl'),
  importLocal: endpoint('skins.importLocal'),
  fetchByName: endpoint('skins.fetchByName'),
  applyRemote: endpoint('skins.applyRemote'),
  gallery: endpoint('skins.gallery'),
  peerSyncStatus: endpoint('skins.peerSyncStatus'),
  installPeerSync: endpoint('skins.installPeerSync'),
}
