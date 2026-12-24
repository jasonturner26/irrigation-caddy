import { useState } from 'react'
import { api } from '../api'
import { refresh, useAction } from '../data'
import { Button, ErrorNote, Field } from '../ui'

export function WeatherKeyForm({ hasKey, onDone }: { hasKey: boolean; onDone?: () => void }) {
  const [key, setKey] = useState('')
  const { busy, error, run } = useAction()
  const save = async (value: string | null) => {
    if (!(await run(value ? 'save' : 'remove', async () => { await api.put('/weather-key', { key: value }); await refresh('settings') }))) return
    setKey('')
    if (value) onDone?.()
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save(key) }}>
      <p className="text-soft">
        Weather comes from Open-Meteo, which needs no key. With a free <a href="https://home.openweathermap.org/users/sign_up" target="_blank" rel="noreferrer" className="font-medium text-accent underline">OpenWeather</a> key,
        the app has a second source to fall back on. The free plan is enough, and the app never uses their paid calls.
      </p>
      {hasKey && <p role="status" className="rounded-xl bg-tint px-4 py-3">A key is saved.</p>}
      <Field label={hasKey ? 'New OpenWeather key' : 'OpenWeather key'} value={key} onChange={(e) => setKey(e.target.value)} autoComplete="off" autoCapitalize="none" autoCorrect="off" spellCheck={false} required />
      <ErrorNote>{error}</ErrorNote>
      <div className="flex gap-2">
        <Button type="submit" busy={busy === 'save'} disabled={!!busy}>Check and save</Button>
        {hasKey && <Button busy={busy === 'remove'} disabled={!!busy} onClick={() => save(null)}>Remove key</Button>}
      </div>
    </form>
  )
}
