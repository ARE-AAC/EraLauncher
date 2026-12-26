import { endpoint } from './bridge'

export const terracottaApi = {
  status: endpoint('terracotta.status'),
  install: endpoint('terracotta.install'),
  idle: endpoint('terracotta.idle'),
  host: endpoint('terracotta.host'),
  join: endpoint('terracotta.join'),
  shutdown: endpoint('terracotta.shutdown'),
}

export const newsApi = {
  feed: endpoint('news.feed'),
}
