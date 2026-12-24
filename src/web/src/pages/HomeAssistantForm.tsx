import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, type HomeAssistant } from '../api'
import { refresh, useAction } from '../data'
import { Button, ErrorNote, Field, Loading, SaveBar, Switch } from '../ui'

export function HomeAssistantForm() {
  const link = useQuery({ queryKey: ['home-assistant'], queryFn: () => api.get<HomeAssistant>('/home-assistant'), refetchInterval: 5000 })
  if (!link.data) return link.error ? <ErrorNote>{link.error.message}</ErrorNote> : <Loading />
  const { host, connected, problem } = link.data
  return (
    <div className="space-y-4">
      <p className="text-sm text-soft">Home Assistant gets a valve and a soil moisture sensor for each zone, a switch and a button for each program, and more. It needs an MQTT broker, such as the free Mosquitto add-on, and the MQTT integration. The garden then appears by itself. From there, Home Assistant can pass zones on to Google Home, Alexa and Apple Home.</p>
      {host && <p role="status" className={`rounded-xl px-4 py-3 ${problem ? 'border border-bad/40 bg-bad/10 text-bad' : 'bg-tint'}`}>{connected ? 'Connected to the broker.' : (problem ?? 'Connecting to the broker…')}</p>}
      <Broker key={host} link={link.data} />
    </div>
  )
}

function Broker({ link }: { link: HomeAssistant }) {
  const [draft, setDraft] = useState({ host: link.host ?? '', port: link.port, tls: link.tls, userName: link.userName ?? '', topic: link.topic, discoveryPrefix: link.discoveryPrefix })
  const [password, setPassword] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  const change = (edit: Partial<typeof draft>) => { setSaved(false); setDraft((d) => ({ ...d, ...edit })) }
  const save = (value: typeof draft) =>
    run(value.host ? 'save' : 'off', async () => { await api.put('/home-assistant', { ...value, password }); await refresh('home-assistant') })
  return (
    <form className="space-y-4" onSubmit={async (e) => {
      e.preventDefault()
      const ok = await save(draft)
      setSaved(ok)
      if (ok) setPassword(null)
    }}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="MQTT broker" hint="Its name or IP address, often that of Home Assistant" required value={draft.host} autoCapitalize="none" autoCorrect="off" onChange={(e) => change({ host: e.target.value })} />
        <Field label="MQTT port" type="number" min={1} max={65535} required value={draft.port || ''} onChange={(e) => change({ port: Number(e.target.value) })} />
        <Field label="MQTT user name" value={draft.userName} autoCapitalize="none" autoComplete="off" onChange={(e) => change({ userName: e.target.value })} />
        <Field label="MQTT password" type="password" autoComplete="new-password" placeholder={link.hasPassword ? 'Stored' : ''} value={password ?? ''} onChange={(e) => { setSaved(false); setPassword(e.target.value) }} />
      </div>
      <Switch label="Encrypt the connection" hint="Only if the broker has a certificate that is trusted. The port is then usually 8883." on={draft.tls} onChange={(tls) => change({ tls, port: tls && draft.port === 1883 ? 8883 : !tls && draft.port === 8883 ? 1883 : draft.port })} />
      <details>
        <summary className="min-h-8 cursor-pointer text-sm font-medium text-accent">Topics</summary>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="This garden's topic" hint="Change it if two gardens share a broker." required value={draft.topic} onChange={(e) => change({ topic: e.target.value })} />
          <Field label="Discovery prefix" hint="As set in Home Assistant" required value={draft.discoveryPrefix} onChange={(e) => change({ discoveryPrefix: e.target.value })} />
        </div>
      </details>
      <SaveBar busy={busy === 'save'} saved={saved} error={error} />
      {link.host && <Button busy={busy === 'off'} onClick={() => save({ ...draft, host: '' })}>Disconnect and forget</Button>}
    </form>
  )
}
