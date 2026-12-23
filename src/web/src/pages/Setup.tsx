import { useState } from 'react'
import { api } from '../api'
import { refresh, useAction, useSettings, useZones } from '../data'
import { deviceDefaults } from '../format'
import { Button, Card, ErrorNote, Field, Loading } from '../ui'
import { ControllerForm } from './ControllerForm'
import { PreferenceFields } from './PreferenceFields'
import { ZonesForm } from './ZonesForm'

const steps = ['Your account', 'Time and units', 'Your controller', 'Your zones']

/** First start. The app shows nothing else until a user and a controller exist. */
export function Setup({ needsUser }: { needsUser: boolean }) {
  const [step, setStep] = useState(needsUser ? 0 : 1)
  return (
    <main className="mx-auto max-w-md space-y-4 p-4 pt-8">
      <div className="flex items-center gap-3">
        <img src="/icon.svg" alt="" className="size-10" />
        <div>
          <p className="text-sm text-soft">Set up, step {step + 1} of {steps.length}</p>
          <h1 className="text-2xl font-semibold">{steps[step]}</h1>
        </div>
      </div>
      <Card>
        {step === 0 && <FirstUser onDone={() => setStep(1)} />}
        {step === 1 && <FirstPreferences onDone={() => setStep(2)} />}
        {step === 2 && (
          <ControllerForm onDone={async () => { await refresh('zones', 'settings'); setStep(3) }} />
        )}
        {step === 3 && <FirstZones />}
      </Card>
    </main>
  )
}

function FirstUser({ onDone }: { onDone: () => void }) {
  const [name, setName] = useState('')
  const [password, setPassword] = useState('')
  const { busy, error, run } = useAction()
  const submit = async () => {
    if (await run('create', () => api.post('/setup/user', { name, password }))) onDone()
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void submit() }}>
      <p className="text-soft">Only people with an account can see or water anything. You can add others later.</p>
      <Field label="Name" value={name} onChange={(e) => setName(e.target.value)} autoComplete="username" autoCapitalize="none" autoFocus required />
      <Field label="Password" hint="At least 10 characters." type="password" minLength={10} value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="new-password" required />
      <ErrorNote>{error}</ErrorNote>
      <Button type="submit" kind="main" busy={busy !== null} className="w-full">Create account</Button>
    </form>
  )
}

function FirstPreferences({ onDone }: { onDone: () => void }) {
  const [value, setValue] = useState(deviceDefaults)
  const settings = useSettings()
  const { busy, error, run } = useAction()
  const submit = async () => {
    if (await run('save', () => api.put('/settings', { ...settings.data, ...value }))) onDone()
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void submit() }}>
      <PreferenceFields value={value} onChange={(change) => setValue((v) => ({ ...v, ...change }))} />
      <ErrorNote>{error ?? settings.error?.message}</ErrorNote>
      <Button type="submit" kind="main" busy={busy !== null} disabled={!settings.data} className="w-full">Continue</Button>
    </form>
  )
}

function FirstZones() {
  const zones = useZones()
  const settings = useSettings()
  if (!zones.data || !settings.data || zones.isFetching) return <Loading />
  return (
    <>
      <p className="mb-4 text-soft">Name each zone, set how long it usually runs, and untick the ones with nothing connected.</p>
      <ZonesForm zones={zones.data} max={settings.data.maxRunMinutes} label="Finish" onDone={() => void refresh('session')} />
    </>
  )
}
