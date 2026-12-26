export function formatZhDownloads(n: number) {
  if (n >= 100_000_000) return (n / 100_000_000).toFixed(2) + ' 亿'
  if (n >= 10_000) return Math.round(n / 10_000) + ' 万'
  return String(n)
}
