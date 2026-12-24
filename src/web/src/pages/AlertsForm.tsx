import { useQuery } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, type AlertKind, type Alerts, type Delivery } from '../api'
import { refresh, useAction, useAlerts } from '../data'
import { currentEndpoint, pushProblem, turnOffPush, turnOnPush } from '../push'
import { Button, ErrorNote, Field, Loading, SaveBar, Switch } from '../ui'

const kinds: { value: AlertKind; label: string }[] = [
  { value: 'Problem', label: 'Something is wrong, such as no contact with the controller' },
  { value: 'ProgramSkipped', label: 'A program was skipped or ended early' },
  { value: 'ProgramWaiting', label: 'A program is waiting for better weather' },
  { value: 'ProgramStarted', label: 'A program has started' },
  { value: 'ProgramFinished', label: 'A program is done' },
  { value: 'MonthlySummary', label: 'A month is over, with how much it took' },
]

export function AlertsForm({ email }: { email: string }) {
  const alerts = useAlerts()
  if (!alerts.data) return alerts.error ? <ErrorNote>{alerts.error.message}</ErrorNote> : <Loading />
  return (
    <div className="space-y-8">
      <Mine alerts={alerts.data} email={email} />
      <Browsers alerts={alerts.data} />
      <Test />
      <DeliveryForm delivery={alerts.data.delivery} />
    </div>
  )
}

const link = 'font-medium text-accent underline'

/** Nobody guesses this, which matters because a topic has no password. */
const randomTopic = () => 'garden-' + [...crypto.getRandomValues(new Uint8Array(12))].map((b) => 'abcdefghjkmnpqrstuvwxyz23456789'[b % 31]).join('')

function Mine({ alerts, email }: { alerts: Alerts; email: string }) {
  const [draft, setDraft] = useState({ kinds: alerts.kinds, ntfyTopic: alerts.ntfyTopic ?? '', byEmail: alerts.byEmail, webAddress: alerts.webAddress ?? '' })
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  const change = (edit: Partial<typeof draft>) => { setSaved(false); setDraft((d) => ({ ...d, ...edit })) }
  return (
    <form className="space-y-4" onSubmit={async (e) => {
      e.preventDefault()
      setSaved(await run('save', async () => { await api.put('/alerts', draft); await refresh('alerts') }))
    }}>
      <fieldset>
        <legend className="mb-1 font-medium">Tell me when</legend>
        {kinds.map((k) => (
          <label key={k.value} className="flex min-h-11 items-center gap-3">
            <input type="checkbox" className="size-5 shrink-0 accent-brand-600" checked={draft.kinds.includes(k.value)} onChange={(e) => change({ kinds: e.target.checked ? [...draft.kinds, k.value] : draft.kinds.filter((x) => x !== k.value) })} />
            {k.label}
          </label>
        ))}
      </fieldset>
      <div className="space-y-2">
        <h3 className="font-medium">On a phone, with ntfy</h3>
        <p className="text-sm text-soft">Install the free <a className={link} href="https://ntfy.sh" target="_blank" rel="noreferrer">ntfy app</a> on an iPhone or Android phone. It needs no account. Subscribe there to the same topic as here. Anyone who knows the topic can read your alerts, so keep it hard to guess.</p>
        <Field label="Topic" value={draft.ntfyTopic} maxLength={64} autoCapitalize="none" autoCorrect="off" spellCheck={false} onChange={(e) => change({ ntfyTopic: e.target.value })} />
        {!draft.ntfyTopic && <Button onClick={() => change({ ntfyTopic: randomTopic() })}>Make one up</Button>}
      </div>
      <Switch label="By email" hint={alerts.delivery.canMail ? `To ${email}` : 'First set up a mail server, below.'} on={draft.byEmail && alerts.delivery.canMail} disabled={!alerts.delivery.canMail} onChange={(byEmail) => change({ byEmail })} />
      <details>
        <summary className="min-h-8 cursor-pointer text-sm font-medium text-accent">Webhook, for home automation</summary>
        <Field label="Web address" type="url" value={draft.webAddress} hint="Called with a POST for each alert. The body is JSON with kind, title, text and atUtc." onChange={(e) => change({ webAddress: e.target.value })} />
      </details>
      <SaveBar busy={busy !== null} saved={saved} error={error} label="Save alerts" />
    </form>
  )
}

function Browsers({ alerts }: { alerts: Alerts }) {
  const here = useQuery({ queryKey: ['push'], queryFn: currentEndpoint })
  const { busy, error, run } = useAction()
  const problem = pushProblem()
  const on = alerts.devices.some((d) => d.endpoint === here.data)
  const act = (name: string, action: () => Promise<void>) => run(name, async () => { try { await action() } finally { await refresh('alerts', 'push') } })
  return (
    <div className="space-y-3">
      <Switch label="In this browser" hint={problem ?? 'Shows a notification, also while the app is closed.'} on={on} busy={busy === 'here'} disabled={!!problem}
        onChange={(next) => act('here', () => (next ? turnOnPush() : turnOffPush(here.data!)))} />
      <ErrorNote>{error}</ErrorNote>
      {alerts.devices.filter((d) => d.endpoint !== here.data).map((d) => (
        <div key={d.endpoint} className="flex items-center justify-between">
          <span>{d.name}</span>
          <button type="button" aria-label={`Stop alerts on ${d.name}`} disabled={!!busy} className="grid size-11 place-items-center text-soft hover:text-bad" onClick={() => act(d.endpoint, () => turnOffPush(d.endpoint))}><Trash2 className="size-5" /></button>
        </div>
      ))}
    </div>
  )
}

function Test() {
  const [results, setResults] = useState<{ route: string; problem: string | null }[] | null>(null)
  const { busy, error, run } = useAction()
  return (
    <div className="space-y-3">
      <Button busy={busy !== null} onClick={() => run('test', async () => { setResults(null); setResults(await api.post('/alerts/test')) })}>Send me a test</Button>
      <ErrorNote>{error}</ErrorNote>
      {results && (
        <div role="status" className="space-y-1">
          {results.length === 0 && <p>There is nowhere to send it yet. Set up one of the ways above and save.</p>}
          {results.map((r) => <p key={r.route} className={r.problem ? 'text-bad' : ''}>{{ ntfy: 'ntfy', push: 'Browsers', email: 'Email', webhook: 'Webhook' }[r.route] ?? r.route}: {r.problem ?? 'sent'}</p>)}
        </div>
      )}
    </div>
  )
}

function DeliveryForm({ delivery }: { delivery: Delivery }) {
  const [draft, setDraft] = useState({
    ntfyServer: delivery.ntfyServer, mailHost: delivery.mailHost ?? '', mailPort: delivery.mailPort, mailUser: delivery.mailUser ?? '', mailFrom: delivery.mailFrom ?? '', checkInAddress: delivery.checkInAddress ?? '',
  })
  const [password, setPassword] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  const change = (edit: Partial<typeof draft>) => { setSaved(false); setDraft((d) => ({ ...d, ...edit })) }
  return (
    <details>
      <summary className="min-h-11 cursor-pointer font-medium text-accent">Mail server, outage check and other options for everyone</summary>
      <form className="space-y-4 pt-2" onSubmit={async (e) => {
        e.preventDefault()
        const ok = await run('save', async () => { await api.put('/alerts/delivery', { ...draft, mailPassword: password }); await refresh('alerts') })
        setSaved(ok)
        if (ok) setPassword(null)
      }}>
        <p className="text-sm text-soft">Any mail account that allows SMTP will do. For a free Gmail account, the server is smtp.gmail.com, the port is 587, and the password is an <a className={link} href="https://myaccount.google.com/apppasswords" target="_blank" rel="noreferrer">app password</a>.</p>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Mail server" value={draft.mailHost} autoCapitalize="none" onChange={(e) => change({ mailHost: e.target.value })} />
          <Field label="Port" type="number" min={1} max={65535} required value={draft.mailPort || ''} onChange={(e) => change({ mailPort: Number(e.target.value) })} />
          <Field label="Mail user name" value={draft.mailUser} autoCapitalize="none" autoComplete="off" onChange={(e) => change({ mailUser: e.target.value })} />
          <Field label="Mail password" type="password" autoComplete="new-password" placeholder={delivery.hasMailPassword ? 'Stored' : ''} value={password ?? ''} onChange={(e) => { setSaved(false); setPassword(e.target.value) }} />
          <Field label="Sender address" type="email" value={draft.mailFrom} onChange={(e) => change({ mailFrom: e.target.value })} />
        </div>
        <Field label="Outage check address" type="url" value={draft.checkInAddress} hint="If this app stops, it can't tell you so itself. A free service such as Healthchecks.io can: it gives you an address, the app calls it every five minutes, and you hear from the service when the calls stop." onChange={(e) => change({ checkInAddress: e.target.value })} />
        <Field label="ntfy server" type="url" required value={draft.ntfyServer} hint="Change this only if you run your own." onChange={(e) => change({ ntfyServer: e.target.value })} />
        <SaveBar busy={busy !== null} saved={saved} error={error} />
      </form>
    </details>
  )
}
