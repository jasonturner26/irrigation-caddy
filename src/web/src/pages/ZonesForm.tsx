import { useState } from 'react'
import { api, type Settings, type Zone, type ZoneType } from '../api'
import { refresh, useAction } from '../data'
import { flow, rainRate, speed } from '../format'
import { GroundFields } from './GroundFields'
import { Amount, Button, ErrorNote, Minutes, Saved, Select, ZoneBadge, inputStyle } from '../ui'

const types: { value: ZoneType; label: string }[] = [
  { value: 'Spray', label: 'Spray heads' }, { value: 'Rotor', label: 'Rotors' }, { value: 'Drip', label: 'Drip' }, { value: 'Other', label: 'Other' },
]

export function ZonesForm({ zones, settings, rates, label, onDone }: {
  zones: Zone[]
  settings: Settings
  /** Also offers the settings that few people need at first. */
  rates?: boolean
  label: string
  onDone?: () => void
}) {
  const [edits, setEdits] = useState(zones)
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  const change = (number: number, edit: Partial<Zone>) => {
    setSaved(false)
    setEdits((all) => all.map((z) => (z.number === number ? { ...z, ...edit } : z)))
  }
  const save = async () => {
    if (await run('save', async () => { await api.put('/zones', edits); await refresh('zones') })) {
      setSaved(true)
      onDone?.()
    }
  }
  const metric = (value: number | null, of: typeof flow) => (value === null ? null : of.toMetric(value, settings))
  const shown = (value: number | null, of: typeof flow) => (value === null ? null : of.number(value, settings))
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save() }}>
      <ul className="divide-y divide-line">
        {edits.map((zone) => (
          <li key={zone.number} className="space-y-2 py-4 first:pt-0">
            <div className="flex items-center gap-3">
              <ZoneBadge number={zone.number} />
              <input
                aria-label={`Name of zone ${zone.number}`}
                value={zone.name}
                maxLength={40}
                required
                onChange={(e) => change(zone.number, { name: e.target.value })}
                className={`${inputStyle} min-w-0 flex-1 ${zone.inUse ? '' : 'text-soft'}`}
              />
              <label className="flex min-h-11 shrink-0 items-center gap-2 text-sm">
                <input type="checkbox" checked={zone.inUse} onChange={(e) => change(zone.number, { inUse: e.target.checked })} className="size-5 accent-brand-600" />
                In use
              </label>
            </div>
            {zone.inUse && (
              <div className="flex flex-wrap items-center gap-2 pl-12">
                <select aria-label={`What ${zone.name} waters with`} value={zone.type} onChange={(e) => change(zone.number, { type: e.target.value as ZoneType })} className={`${inputStyle} min-w-32 flex-1`}>
                  {types.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
                </select>
                <Minutes label={`Usual time for ${zone.name}`} value={zone.defaultMinutes} max={settings.maxRunMinutes} onChange={(defaultMinutes) => change(zone.number, { defaultMinutes })} />
              </div>
            )}
            {zone.inUse && rates && (
              <details className="pl-12">
                <summary className="min-h-8 cursor-pointer text-sm font-medium text-accent">Plants and soil</summary>
                <GroundFields zone={zone} settings={settings} onChange={(edit) => change(zone.number, { ground: { ...zone.ground, ...edit } })} />
              </details>
            )}
            {zone.inUse && rates && (
              <details className="pl-12">
                <summary className="min-h-8 cursor-pointer text-sm font-medium text-accent">
                  Wind, cover and water rates
                </summary>
                <div className="grid gap-3 pt-2 sm:grid-cols-2">
                  <Select label="In wind" value={zone.windRule} onPick={(v) => change(zone.number, { windRule: v as Zone['windRule'], ownWindLimit: v === 'Own' ? (zone.ownWindLimit ?? 25) : null })} options={[
                    { value: 'Usual', label: zone.type === 'Drip' ? 'Waters anyway, as drip' : 'Uses the usual limit' }, { value: 'Own', label: 'Has its own limit' }, { value: 'None', label: 'Waters anyway' },
                  ]} />
                  {zone.windRule === 'Own' && <Amount label="Its wind limit" unit={speed.unit(settings)} required value={shown(zone.ownWindLimit, speed)} onChange={(v) => change(zone.number, { ownWindLimit: metric(v, speed) })} />}
                  <label className="flex min-h-11 items-center gap-2 sm:col-span-2">
                    <input type="checkbox" checked={zone.covered} onChange={(e) => change(zone.number, { covered: e.target.checked })} className="size-5 accent-brand-600" />
                    Under cover, so rain doesn't reach it
                  </label>
                  <Amount label="Water used" unit={flow.unit(settings)} value={shown(zone.litresPerMinute, flow)} onChange={(v) => change(zone.number, { litresPerMinute: metric(v, flow) })} />
                  <Amount label="Depth it waters" unit={rainRate.unit(settings)} value={shown(zone.millimetresPerHour, rainRate)} onChange={(v) => change(zone.number, { millimetresPerHour: metric(v, rainRate) })} />
                </div>
              </details>
            )}
          </li>
        ))}
      </ul>
      <ErrorNote>{error}</ErrorNote>
      <div className="flex items-center gap-3">
        <Button type="submit" kind="main" busy={busy !== null} className="flex-1 sm:flex-none">{label}</Button>
        <Saved when={saved} />
      </div>
    </form>
  )
}
