type PendingCall = {
  resolve: (value: any) => void
  reject: (err: Error) => void
}

type EventListener = (data: any) => void

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (msg: string) => void
        addEventListener: (type: 'message', listener: (ev: { data: any }) => void) => void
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
          const payload = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data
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

  public call<T = any>(method: string, params?: Record<string, any>): Promise<T> {
    if (!window.chrome?.webview) {
      return Promise.reject(new Error(`WebView2 宿主未连接 (${method})`))
    }
    const id = `rpc_${++this.seq}_${Date.now()}`
    return new Promise<T>((resolve, reject) => {
      this.pending.set(id, { resolve, reject })
      window.chrome!.webview!.postMessage(JSON.stringify({ id, method, params: params ?? {} }))
    })
  }

  public on(event: string, listener: EventListener): () => void {
    if (!this.listeners.has(event)) this.listeners.set(event, new Set())
    this.listeners.get(event)!.add(listener)
    return () => this.listeners.get(event)?.delete(listener)
  }
}

export const bridge = new EraRpcBridge()
