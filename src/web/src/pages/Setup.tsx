import { useState } from 'react'
import { api } from '../api'
import { refresh, useAction, useLive, useSettings, useZones } from '../data'
import { deviceDefaults } from '../format'
import { Button, Card, ErrorNote, Loading } from '../ui'
import { AccountFields, PasswordField } from './AccountFields'
import { ControllerForm } from './ControllerForm'
import { ControllerOptionsForm } from './ControllerOptionsForm'
import { LocationForm } from './LocationForm'
import { PreferenceFields } from './PreferenceFields'
import { WeatherKeyForm } from './WeatherKeyForm'
import { ZonesForm } from './ZonesForm'

const steps = ['Your account', 'Units and time', 'Your controller', 'Your zones', 'Where your garden is', 'A second weather source']

/** First start. The app shows nothing else until it is done or skipped to the end. */
export function Setup({ needsUser, onDone }: { needsUser: boolean; onDone: () => void }) {
  const [step, setStep] = useState(needsUser ? 0 : 1)
  const settings = useSettings()
  const next = () => setStep((s) => s + 1)
  const finish = async () => { await refresh('session'); onDone() }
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
        {step === 0 && <FirstUser onDone={async () => { await refresh('session', 'settings'); next() }} />}
        {step === 1 && <FirstPreferences onDone={next} />}
        {step === 2 && <ControllerForm onDone={async () => { await refresh('zones', 'settings', 'live'); next() }} />}
        {step === 3 && <FirstZones onDone={next} />}
        {step === 4 && (settings.data ? (
          <div className="space-y-4">
            <p className="text-soft">The app uses this to watch the wind and rain. It is sent only to the weather services.</p>
            <LocationForm settings={settings.data} setsTimeZone onDone={next} />
            <Button className="w-full" onClick={next}>Skip for now</Button>
          </div>
        ) : <Loading />)}
        {step === 5 && (
          <div className="space-y-4">
            <WeatherKeyForm hasKey={false} onDone={finish} />
            <Button kind="main" className="w-full" onClick={finish}>Finish without a key</Button>
          </div>
        )}
      </Card>
    </main>
  )
}

function FirstUser({ onDone }: { onDone: () => void }) {
  const [account, setAccount] = useState({ email: '', name: '' })
  const [password, setPassword] = useState('')
  const { busy, error, run } = useAction()
  const submit = async () => {
    if (await run('create', () => api.post('/setup/user', { ...account, password }))) onDone()
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void submit() }}>
      <p className="text-soft">Only people with an account can see or water anything. You can add others later.</p>
      <AccountFields value={account} onChange={(change) => setAccount((a) => ({ ...a, ...change }))} />
      <PasswordField value={password} onChange={setPassword} />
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
    if (await run('save', async () => { await api.put('/settings', { ...settings.data, ...value }); await refresh('settings') })) onDone()
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void submit() }}>
      <PreferenceFields value={value} onChange={(change) => setValue((v) => ({ ...v, ...change }))} />
      <ErrorNote>{error ?? settings.error?.message}</ErrorNote>
      <Button type="submit" kind="main" busy={busy !== null} disabled={!settings.data} className="w-full">Continue</Button>
    </form>
  )
}

function FirstZones({ onDone }: { onDone: () => void }) {
  const zones = useZones()
  const settings = useSettings()
  const live = useLive()
  if (!zones.data || !settings.data || zones.isFetching) return <Loading />
  return (
    <div className="space-y-5">
      {live.data?.health.options && <div className="border-b border-line pb-5"><ControllerOptionsForm /></div>}
      <p className="text-soft">Name each zone, say what it waters with and how long it usually runs, and untick the ones with nothing connected.</p>
      <ZonesForm zones={zones.data} settings={settings.data} label="Continue" onDone={onDone} />
    </div>
  )
}
