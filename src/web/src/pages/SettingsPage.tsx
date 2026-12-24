import { useQuery } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, type Settings, type User } from '../api'
import { refresh, useAction, useLive, useSession, useSettings, useZones } from '../data'
import { Button, Card, ErrorNote, Field, Fold, Loading, Saved, Switch } from '../ui'
import { AccountFields, PasswordField } from './AccountFields'
import { AlertsForm } from './AlertsForm'
import { ConnectionsForm } from './ConnectionsForm'
import { ControllerForm } from './ControllerForm'
import { ControllerOptionsForm } from './ControllerOptionsForm'
import { HomeAssistantForm } from './HomeAssistantForm'
import { LocationForm } from './LocationForm'
import { PreferenceFields } from './PreferenceFields'
import { PriceForm } from './PriceForm'
import { RulesForm } from './RulesForm'
import { StationsForm } from './StationsForm'
import { WeatherKeyForm } from './WeatherKeyForm'
import { ZonesForm } from './ZonesForm'

export function SettingsPage() {
  const settings = useSettings()
  const zones = useZones()
  const session = useSession()
  const problem = settings.error ?? zones.error ?? session.error
  if (!settings.data || !zones.data || !session.data?.user) return problem ? <ErrorNote>{problem.message}</ErrorNote> : <Loading />
  const s = settings.data
  const user = session.data.user
  return (
    <>
      <h1 className="text-2xl font-semibold">Settings</h1>
      {!user.email.includes('@') && (
        <p role="status" className="rounded-xl bg-tint px-4 py-3">You still sign in with the name {user.email}. Add your email under Your account.</p>
      )}
      <Winter />
      <Fold title="Zones" hint="Names, types, usual times, plants, soil and wind">
        <ZonesForm key={`${s.controllerAddress} ${s.units} ${zones.data.length}`} zones={zones.data} settings={s} rates label="Save zones" />
      </Fold>
      <Fold title="Wind, rain and watering rules" hint="When programs wait or skip"><RulesForm settings={s} /></Fold>
      <Fold title="Alerts" hint="On your phone, in a browser or by email"><AlertsForm email={user.email} /></Fold>
      <Fold title="Assistants and shortcuts" hint="Set up by talking to an AI, or water with Siri"><ConnectionsForm settings={s} /></Fold>
      <Fold title="Home Assistant" hint="Also the way to Google Home, Alexa and Apple Home"><HomeAssistantForm /></Fold>
      <Fold title="Place" hint={s.placeName ?? (s.latitude === null ? 'Not set, so there is no weather yet' : `${s.latitude}, ${s.longitude}`)}>
        <LocationForm key={`${s.latitude} ${s.longitude}`} settings={s} />
      </Fold>
      <Fold title="Weather stations" hint="Measured wind and rain, from an airport or your own garden"><StationsForm settings={s} /></Fold>
      <Fold title="Second weather source" hint={s.hasOpenWeatherKey ? 'OpenWeather' : 'None, and none is needed'}><WeatherKeyForm hasKey={s.hasOpenWeatherKey} /></Fold>
      <Fold title="Units, time and limits"><General settings={s} /></Fold>
      <Fold title="Water price" hint={s.waterPrice === null ? 'Optional, for costs in reports' : undefined}><PriceForm key={s.units} settings={s} /></Fold>
      <Fold title="Master valve and rain sensor"><ControllerOptionsForm /></Fold>
      <Fold title="Controller" hint={s.controllerAddress ?? undefined}>
        <ControllerForm address={s.controllerAddress} onDone={() => refresh('settings', 'zones', 'controller-programs', 'live')} />
      </Fold>
      <Fold title="People" hint="Everyone here can change everything"><People self={user} /></Fold>
      <Fold title="Your account" hint={user.email}>
        <div className="space-y-8"><YourAccount user={user} /><Password /></div>
      </Fold>
      <p className="text-center text-sm text-soft">Version {session.data.version}</p>
    </>
  )
}

function YourAccount({ user }: { user: User }) {
  const [account, setAccount] = useState({ email: user.email, name: user.name })
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  return (
    <form className="space-y-4" onSubmit={async (e) => {
      e.preventDefault()
      setSaved(await run('save', async () => { await api.put('/profile', account); await refresh('session', 'users') }))
    }}>
      <AccountFields value={account} onChange={(change) => { setSaved(false); setAccount((a) => ({ ...a, ...change })) }} />
      <ErrorNote>{error}</ErrorNote>
      <div className="flex items-center gap-3"><Button type="submit" kind="main" busy={busy !== null}>Save</Button><Saved when={saved} /></div>
    </form>
  )
}

function Winter() {
  const live = useLive()
  const { busy, error, run } = useAction()
  const on = live.data?.winterMode ?? false
  const change = (next: boolean) =>
    run('winter', async () => {
      try { await api.put('/winter-mode', { on: next }) } finally { await refresh('live', 'settings') }
    })
  return (
    <Card>
      <Switch label="Winter mode" hint="Keeps the controller switched off, so nothing can water, until you turn this off." on={on} busy={busy !== null} disabled={!live.data} onChange={change} />
      {error && <div className="mt-3"><ErrorNote>{error}</ErrorNote></div>}
    </Card>
  )
}

function General({ settings }: { settings: Settings }) {
  const [draft, setDraft] = useState(settings)
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  const change = (edit: Partial<Settings>) => { setSaved(false); setDraft((d) => ({ ...d, ...edit })) }
  return (
    <form className="space-y-4" onSubmit={async (e) => {
      e.preventDefault()
      setSaved(await run('save', async () => { await api.put('/settings', draft); await refresh('settings') }))
    }}>
      <PreferenceFields value={draft} onChange={change} />
      <Field label="Longest run for one zone, in minutes" type="number" min={1} max={720} required value={draft.maxRunMinutes || ''} onChange={(e) => change({ maxRunMinutes: Number(e.target.value) })} />
      <Switch label="Keep the controller's clock right" hint="Its own programs start by that clock." on={draft.keepControllerClockCorrect} onChange={(keepControllerClockCorrect) => change({ keepControllerClockCorrect })} />
      <ErrorNote>{error}</ErrorNote>
      <div className="flex items-center gap-3">
        <Button type="submit" kind="main" busy={busy !== null} className="flex-1 sm:flex-none">Save</Button>
        <Saved when={saved} />
      </div>
    </form>
  )
}

function People({ self }: { self: User }) {
  const users = useQuery({ queryKey: ['users'], queryFn: () => api.get<User[]>('/users') })
  const [account, setAccount] = useState({ email: '', name: '' })
  const [password, setPassword] = useState('')
  const [removing, setRemoving] = useState<string | null>(null)
  const { busy, error, run } = useAction()
  if (!users.data) return <Loading />
  const add = () =>
    run('add', async () => {
      await api.post('/users', { ...account, password })
      setAccount({ email: '', name: '' })
      setPassword('')
      await refresh('users')
    })
  return (
    <div className="space-y-4">
      <ul className="divide-y divide-line">
        {users.data.map((user) => (
          <li key={user.id} className="flex min-h-13 items-center justify-between gap-3">
            <span className="min-w-0 py-2"><span className="block break-words">{user.name}{user.id === self.id && <span className="text-soft"> (you)</span>}</span><span className="block text-sm break-all text-soft">{user.email}</span></span>
            {user.id !== self.id && (removing === user.id ? (
              <span className="flex gap-2">
                <Button kind="stop" busy={busy === user.id} onClick={() => run(user.id, async () => { await api.delete(`/users/${user.id}`); await refresh('users') })}>Remove</Button>
                <Button onClick={() => setRemoving(null)}>Keep</Button>
              </span>
            ) : (
              <button type="button" aria-label={`Remove ${user.name}`} className="grid size-11 place-items-center text-soft hover:text-bad" onClick={() => setRemoving(user.id)}>
                <Trash2 className="size-5" />
              </button>
            ))}
          </li>
        ))}
      </ul>
      <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); void add() }}>
        <h3 className="font-medium">Add someone</h3>
        <AccountFields own={false} value={account} onChange={(change) => setAccount((a) => ({ ...a, ...change }))} />
        <PasswordField label="Their password" value={password} onChange={setPassword} />
        <ErrorNote>{error}</ErrorNote>
        <Button type="submit" busy={busy === 'add'}>Add person</Button>
      </form>
    </div>
  )
}

function Password() {
  const [currentPassword, setCurrent] = useState('')
  const [newPassword, setNew] = useState('')
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  return (
    <form className="space-y-3" onSubmit={async (e) => {
      e.preventDefault()
      const ok = await run('change', () => api.put('/password', { currentPassword, newPassword }))
      setSaved(ok)
      if (ok) { setCurrent(''); setNew('') }
    }}>
      <Field label="Current password" type="password" value={currentPassword} onChange={(e) => setCurrent(e.target.value)} autoComplete="current-password" required />
      <Field label="New password" hint="At least 10 characters. Other devices are signed out." type="password" minLength={10} value={newPassword} onChange={(e) => setNew(e.target.value)} autoComplete="new-password" required />
      <ErrorNote>{error}</ErrorNote>
      <div className="flex items-center gap-3">
        <Button type="submit" busy={busy !== null}>Change password</Button>
        {saved && <span role="status" className="text-soft">Changed</span>}
      </div>
    </form>
  )
}
