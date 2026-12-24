import { useState } from 'react'
import { api, type Parity, type Rules, type Settings } from '../api'
import { refresh, useAction, useRules } from '../data'
import { degrees, rain, speed } from '../format'
import { Amount, Choice, DayPicker, ErrorNote, Field, Loading, SaveBar, Select } from '../ui'

export function RulesForm({ settings }: { settings: Settings }) {
  const rules = useRules()
  if (!rules.data) return rules.error ? <ErrorNote>{rules.error.message}</ErrorNote> : <Loading />
  return <Form key={settings.units} rules={rules.data} settings={settings} />
}

function Form({ rules, settings: s }: { rules: Rules; settings: Settings }) {
  const [draft, setDraft] = useState(rules)
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  const change = (edit: Partial<Rules>) => { setSaved(false); setDraft((d) => ({ ...d, ...edit })) }
  const amount = (key: 'windLimit' | 'gustLimit' | 'recentRain' | 'comingRain' | 'freeze', label: string, of: { unit: (s: Settings) => string; number: (n: number, s: Settings) => number; toMetric: (n: number, s: Settings) => number }) => (
    <Amount label={label} unit={of.unit(s)} signed={key === 'freeze'} value={draft[key] === null ? null : of.number(draft[key], s)} onChange={(v) => change({ [key]: v === null ? null : of.toMetric(v, s) })} />
  )
  return (
    <form className="space-y-5" onSubmit={async (e) => {
      e.preventDefault()
      setSaved(await run('save', async () => { await api.put('/rules', draft); await refresh('rules', 'upcoming') }))
    }}>
      <p className="text-soft">Programs follow these. Runs that you start by hand don't. An empty field switches that rule off.</p>
      <div className="grid gap-3 sm:grid-cols-2">
        {amount('windLimit', 'Too windy above', speed)}
        {amount('gustLimit', 'Or with gusts above', speed)}
      </div>
      <Choice label="When it is too windy" value={draft.whenWindy} onPick={(whenWindy) => change({ whenWindy })} options={[{ value: 'Wait', label: 'Wait for calm' }, { value: 'Skip', label: 'Skip' }]} />
      <p className="text-sm text-soft">Drip ignores wind. Each zone can have its own limit, under Zones. Each program has its own time to give up.</p>
      <div className="grid gap-3 sm:grid-cols-2">
        {amount('recentRain', 'Skip after rain in the last day', rain)}
        {amount('comingRain', 'Skip before rain in the next day', rain)}
        {amount('freeze', 'Skip if it gets as cold as', degrees)}
      </div>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Give programs this share of their water (%)" hint="Lower it to save water in a drought." type="number" min={10} max={200} required value={draft.waterPercent || ''} onChange={(e) => change({ waterPercent: Number(e.target.value) })} />
        <Amount label="What a lawn loses on a hot day" unit={rain.unit(s)} hint="Programs that follow the seasons give all their minutes then." required value={rain.number(draft.peakNeed, s)} onChange={(v) => change({ peakNeed: v === null ? 0 : rain.toMetric(v, s) })} />
      </div>
      <h3 className="font-medium">Local watering rules</h3>
      <DayPicker legend="Watering is allowed on" days={draft.allowedDays} onChange={(allowedDays) => change({ allowedDays })} />
      <Select label="Dates" value={draft.allowedParity} onPick={(v) => change({ allowedParity: v as Parity })} options={[{ value: 'Any', label: 'All dates' }, { value: 'Odd', label: 'Odd dates only' }, { value: 'Even', label: 'Even dates only' }]} />
      <div className="grid grid-cols-2 gap-3">
        <Field label="No watering from" type="time" value={draft.notFrom?.slice(0, 5) ?? ''} onChange={(e) => change({ notFrom: e.target.value ? e.target.value + ':00' : null })} />
        <Field label="Until" type="time" value={draft.notUntil?.slice(0, 5) ?? ''} onChange={(e) => change({ notUntil: e.target.value ? e.target.value + ':00' : null })} />
      </div>
      <SaveBar busy={busy !== null} saved={saved} error={error} label="Save rules" />
    </form>
  )
}
