import { api } from './api'

/** Why this browser can't receive messages, or null if it can. */
export function pushProblem() {
  if (!isSecureContext) return 'Browsers allow this only when the app is opened over HTTPS.'
  if ('serviceWorker' in navigator && 'PushManager' in window) return null
  return /iPhone|iPad/.test(navigator.userAgent)
    ? 'On an iPhone, first add this app to the Home Screen from the Share menu, then open it there.'
    : "This browser can't receive messages."
}

const worker = () => navigator.serviceWorker.register('/sw.js')

/** This browser's address for messages, if it has one. */
export async function currentEndpoint() {
  if (pushProblem()) return null
  return (await (await worker()).pushManager.getSubscription())?.endpoint ?? null
}

export async function turnOnPush() {
  if ((await Notification.requestPermission()) !== 'granted') throw new Error('The browser refused. Allow notifications for this site in its settings.')
  const { key } = await api.post<{ key: string }>('/alerts/push-key')
  await worker()
  const { pushManager } = await navigator.serviceWorker.ready
  const subscription = await pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: key })
  const { keys } = subscription.toJSON()
  await api.post('/alerts/devices', { endpoint: subscription.endpoint, key: keys!.p256dh, auth: keys!.auth, name: deviceName() })
}

export async function turnOffPush(endpoint: string) {
  await api.delete('/alerts/devices', { endpoint })
  if ((await currentEndpoint()) === endpoint) await (await (await worker()).pushManager.getSubscription())?.unsubscribe()
}

function deviceName() {
  const agent = navigator.userAgent
  const device = ['iPhone', 'iPad', 'Android', 'Windows', 'Mac', 'Linux'].find((d) => agent.includes(d)) ?? 'Device'
  const browser = agent.includes('Edg/') ? 'Edge' : agent.includes('Firefox') ? 'Firefox' : agent.includes('Chrome') ? 'Chrome' : agent.includes('Safari') ? 'Safari' : ''
  return `${device} ${browser}`.trim()
}
