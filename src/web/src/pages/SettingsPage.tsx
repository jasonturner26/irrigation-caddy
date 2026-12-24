import { useQuery } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, type Settings, type User } from '../api'
import { queryClient, refresh, useAction, useLive, useSession, useSettings, useZones } from '../data'
import { Button, Card, ErrorNote, Field, Loading, Switch } from '../ui'
import { ControllerForm } from './ControllerForm'
import { PreferenceFields } from './PreferenceFields'
import { ZonesForm } from './ZonesForm'

export function SettingsPage() {
  const settings = useSettings()
  const zones = useZones()
  const session = useSession()
  const { busy, error, run } = useAction()
  const problem = settings.error ?? zones.error
  if (!settings.data || !zones.data) return problem ? <ErrorNote>{problem.message}</ErrorNote> : <Loading />
  return (
    <>
      <h1 className="text-2xl font-semibold">Settings</h1>
      <Winter />
      <Card title="Zones"><ZonesForm key={`${settings.data.controllerType} ${settings.data.controllerAddress} ${zones.data.length}`} zones={zones.data} max={settings.data.maxRunMinutes} label="Save zones" /></Card>
      <Card title="General"><General settings={settings.data} /></Card>
      <Card title="Controller">
        <ControllerForm type={settings.data.controllerType} address={settings.data.controllerAddress}
          onDone={() => refresh('settings', 'zones', 'programs', 'live')} />
      </Card>
      <Card title="People"><People /></Card>
      <Card title="Your password"><Password /></Card>
      <ErrorNote>{error}</ErrorNote>
      <Button className="w-full" busy={busy !== null} onClick={() => run('out', async () => { await api.delete('/session'); await queryClient.resetQueries() })}>
        Sign out {session.data?.user}
      </Button>
      <p className="text-center text-sm text-soft">Version {session.data?.version}</p>
    </>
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
        {saved && <span role="status" className="text-soft">Saved</span>}
      </div>
    </form>
  )
}

function People() {
  const session = useSession()
  const users = useQuery({ queryKey: ['users'], queryFn: () => api.get<User[]>('/users') })
  const [name, setName] = useState('')
  const [password, setPassword] = useState('')
  const [removing, setRemoving] = useState<string | null>(null)
  const { busy, error, run } = useAction()
  if (!users.data) return <Loading />
  const add = () =>
    run('add', async () => {
      await api.post('/users', { name, password })
      setName('')
      setPassword('')
      await refresh('users')
    })
  return (
    <div className="space-y-4">
      <ul className="divide-y divide-line">
        {users.data.map((user) => (
          <li key={user.id} className="flex min-h-13 items-center justify-between gap-3">
            <span className="break-all">{user.name}{user.name === session.data?.user && <span className="text-soft"> (you)</span>}</span>
            {user.name !== session.data?.user && (removing === user.id ? (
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
        <Field label="New person's name" value={name} onChange={(e) => setName(e.target.value)} autoComplete="off" autoCapitalize="none" required />
        <Field label="Their password" hint="At least 10 characters." type="password" minLength={10} value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="new-password" required />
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
