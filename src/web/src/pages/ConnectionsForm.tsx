import { useQuery } from '@tanstack/react-query'
import { Check, Copy, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, type AccessKey, type Settings } from '../api'
import { refresh, useAction, usePrograms, useQuickStarts } from '../data'
import { when } from '../format'
import { Button, ErrorNote, Field, Loading, Select } from '../ui'
import { Powers } from './Powers'

export function ConnectionsForm({ settings }: { settings: Settings }) {
  return (
    <div className="space-y-8">
      <Assistants />
      <Shortcuts />
      <Keys settings={settings} />
    </div>
  )
}

function Copyable({ label, text }: { label: string; text: string }) {
  const [copied, setCopied] = useState(false)
  // Browsers allow copying only over HTTPS. Elsewhere the text can still be selected.
  const copy = navigator.clipboard && (() => navigator.clipboard.writeText(text).then(() => { setCopied(true); setTimeout(() => setCopied(false), 2000) }, () => {}))
  return (
    <div>
      <p className="mb-1 text-sm font-medium">{label}</p>
      <div className="flex items-center gap-1 rounded-xl border border-line bg-page pl-3">
        <code className="min-w-0 flex-1 py-2.5 text-sm break-all select-all">{text}</code>
        {copy && <button type="button" aria-label={`Copy: ${label}`} className="grid size-11 shrink-0 place-items-center text-soft hover:text-ink" onClick={copy}>{copied ? <Check className="size-5 text-accent" /> : <Copy className="size-5" />}</button>}
      </div>
    </div>
  )
}

function Assistants() {
  const address = `${location.origin}/mcp`
  const https = location.protocol === 'https:'
  return (
    <section className="space-y-3">
      <h3 className="font-medium">Set up by talking to an AI</h3>
      <p className="text-sm text-soft">An assistant such as Claude can interview you about the garden, then set up zones, rules and programs for you. It shows its plan before it saves. Later it can answer questions and start or stop watering.</p>
      <Copyable label="Address for the assistant" text={address} />
      <ul className="list-disc space-y-2 pl-5 text-sm text-soft">
        <li><strong className="text-ink">Claude app or website:</strong> in its settings, under Connectors, add a custom connector with this address. This works only if the app can be reached from the internet over HTTPS.{!https && ' You are not using HTTPS now.'}</li>
        <li><strong className="text-ink">Claude Code, also at home without HTTPS:</strong> run this in a terminal, then type /mcp to sign in.</li>
      </ul>
      <Copyable label="For Claude Code" text={`claude mcp add --transport http garden ${address}`} />
      <p className="text-sm text-soft">Then say: “Set up my garden watering.” Other assistants that speak MCP work in the same way. If yours can't sign in, give it an access key from below as a bearer token.</p>
    </section>
  )
}

function Shortcuts() {
  const programs = usePrograms().data ?? []
  const starts = useQuickStarts().data ?? []
  const [action, setAction] = useState('')
  const options = [
    ...starts.map((q) => ({ value: `POST /api/quick-starts/${q.id}/run`, label: `Start ${q.name}` })),
    ...programs.map((p) => ({ value: `POST /api/programs/${p.id}/run`, label: `Run ${p.name}` })),
    { value: 'DELETE /api/runs/current', label: 'Stop watering' },
  ]
  const [method, path] = (options.find((o) => o.value === action) ?? options[0]!).value.split(' ')
  return (
    <section className="space-y-3">
      <h3 className="font-medium">Siri and other shortcuts</h3>
      <p className="text-sm text-soft">On an iPhone, make a shortcut in the Shortcuts app with the action “Get Contents of URL”, and name it what you will say to Siri. On Android, apps such as HTTP Shortcuts do the same.</p>
      <Select label="What it should do" value={options.some((o) => o.value === action) ? action : options[0]!.value} onPick={setAction} options={options} />
      <Copyable label="URL" text={location.origin + path} />
      <p className="text-sm">Method: <strong>{method}</strong></p>
      <p className="text-sm">Header: <strong>Authorization</strong> with the text <strong>Bearer</strong>, a space and an access key that may water</p>
    </section>
  )
}

function Keys({ settings }: { settings: Settings }) {
  const keys = useQuery({ queryKey: ['keys'], queryFn: () => api.get<AccessKey[]>('/keys') })
  const [name, setName] = useState('')
  const [powers, setPowers] = useState({ mayWater: true, mayChange: false })
  const [made, setMade] = useState<string | null>(null)
  const [removing, setRemoving] = useState<string | null>(null)
  const { busy, error, run } = useAction()
  if (!keys.data) return keys.error ? <ErrorNote>{keys.error.message}</ErrorNote> : <Loading />
  return (
    <section className="space-y-4">
      <div>
        <h3 className="font-medium">Your access keys</h3>
        <p className="text-sm text-soft">Each lets one assistant or shortcut act for you. None can see accounts, passwords or alerts.</p>
      </div>
      {keys.data.length > 0 && (
        <ul className="divide-y divide-line">
          {keys.data.map((k) => (
            <li key={k.id} className="flex min-h-13 items-center justify-between gap-3 py-2">
              <span className="min-w-0">
                <span className="block break-words">{k.name}</span>
                <span className="block text-sm text-soft">{['Sees', k.mayWater && 'waters', k.mayChange && 'changes'].filter(Boolean).join(', ')}. {k.lastUsedAtUtc ? `Last used ${when(k.lastUsedAtUtc, settings)}` : 'Never used'}</span>
              </span>
              {removing === k.id ? (
                <span className="flex shrink-0 gap-2">
                  <Button kind="stop" busy={busy === k.id} onClick={() => run(k.id, async () => { await api.delete(`/keys/${k.id}`); await refresh('keys') })}>Remove</Button>
                  <Button onClick={() => setRemoving(null)}>Keep</Button>
                </span>
              ) : <button type="button" aria-label={`Remove ${k.name}`} className="grid size-11 shrink-0 place-items-center text-soft hover:text-bad" onClick={() => setRemoving(k.id)}><Trash2 className="size-5" /></button>}
            </li>
          ))}
        </ul>
      )}
      {made && (
        <div role="status" className="space-y-2 rounded-xl bg-tint p-3">
          <Copyable label="Your new key" text={made} />
          <p className="text-sm">Copy it now. It won't be shown again. Treat it like a password.</p>
        </div>
      )}
      <form className="space-y-4" onSubmit={(e) => {
        e.preventDefault()
        void run('add', async () => {
          setMade((await api.post<{ key: string }>('/keys', { name, ...powers })).key)
          setName('')
          await refresh('keys')
        })
      }}>
        <Field label="Name for a new key" placeholder="Siri on my phone" maxLength={60} required value={name} onChange={(e) => setName(e.target.value)} />
        <Powers value={powers} onChange={setPowers} />
        <ErrorNote>{error}</ErrorNote>
        <Button type="submit" busy={busy === 'add'}>Make a key</Button>
      </form>
    </section>
  )
}
