import type { RpcContractMap, EventMap } from './contracts'
export type { RpcContractMap } from './contracts'

type Frame = { event?: string; data?: unknown; id?: string; ok?: boolean; error?: string }

type PendingCall = {
  resolve: (value: unknown) => void
  reject: (err: Error) => void
}

type EventListener = (data: unknown) => void

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (msg: string) => void
        addEventListener: (type: 'message', listener: (ev: { data: string | Frame }) => void) => void
      }
    }
  }
}

class EraRpcBridge {
  private seq = 0
  private pending = new Map<string, PendingCall>()
  private listeners = new Map<string, Set<EventListener>>()
  public readonly isHostAvailable: boolean

  constructor() {
    this.isHostAvailable = Boolean(window.chrome?.webview)
    if (window.chrome?.webview) {
      window.chrome.webview.addEventListener('message', (ev) => {
        try {
          const payload: Frame = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data
          if (payload.event) {
            const set = this.listeners.get(payload.event)
            if (set) set.forEach((fn) => fn(payload.data))
            return
          }
          if (payload.id && this.pending.has(payload.id)) {
            const call = this.pending.get(payload.id)!
            this.pending.delete(payload.id)
            if (payload.ok) call.resolve(payload.data)
            else call.reject(new Error(payload.error || '未知错误'))
          }
        } catch (err) {
          console.error('[EraBridge] parse error', err)
        }
      })
    }
  }

  public call<K extends keyof RpcContractMap>(method: K, params: RpcContractMap[K]['input']): Promise<RpcContractMap[K]['output']> {
    if (!window.chrome?.webview) {
      return Promise.reject(new Error(`WebView2 宿主未连接 (${method})`))
    }
    const id = `rpc_${++this.seq}_${Date.now()}`
    return new Promise<RpcContractMap[K]['output']>((resolve, reject) => {
      this.pending.set(id, { resolve: value => resolve(value as RpcContractMap[K]['output']), reject })
      window.chrome!.webview!.postMessage(JSON.stringify({ id, method, params: params ?? {} }))
    })
  }

  public on<K extends keyof EventMap>(event: K, handler: (data: EventMap[K]) => void): () => void {
    const listener: EventListener = value => handler(value as EventMap[K])
    if (!this.listeners.has(event)) this.listeners.set(event, new Set())
    this.listeners.get(event)!.add(listener)
    return () => this.listeners.get(event)?.delete(listener)
  }
}

export const bridge = new EraRpcBridge()

export function endpoint<K extends keyof RpcContractMap>(method: K) {
  return (params: RpcContractMap[K]['input']) => bridge.call(method, params)
}

export function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : String(error)
}
