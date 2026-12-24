import type { Ground, Settings, Zone } from '../api'
import { depth } from '../format'
import { Amount, Field, Select } from '../ui'

const soils = [
  { value: 'Sand', label: 'Sand: gritty, falls apart' }, { value: 'SandyLoam', label: 'Sandy loam: holds a ball that breaks' }, { value: 'Loam', label: 'Loam: soft, holds a ball' },
  { value: 'ClayLoam', label: 'Clay loam: rolls into a short ribbon' }, { value: 'Clay', label: 'Clay: sticky, rolls into a long ribbon' },
]

/** What the soil estimate needs to know. Everything has a sensible start, so none of it must be filled in. */
export function GroundFields({ zone, settings: s, onChange }: { zone: Zone; settings: Settings; onChange: (edit: Partial<Ground>) => void }) {
  const g = zone.ground
  const pick = <K extends keyof Ground>(key: K) => (value: string) => onChange({ [key]: value } as Partial<Ground>)
  return (
    <div className="grid gap-3 pt-2 sm:grid-cols-2">
      <Select label="What grows there" value={g.plant ?? (zone.type === 'Drip' ? 'Flowers' : 'Lawn')} onPick={pick('plant')} options={[
        { value: 'Lawn', label: 'Lawn' }, { value: 'Vegetables', label: 'Vegetables' }, { value: 'Flowers', label: 'Flowers' }, { value: 'Shrubs', label: 'Shrubs' }, { value: 'Trees', label: 'Trees' },
      ]} />
      <Select label="Soil, when a damp handful is squeezed" value={g.soil} onPick={pick('soil')} options={soils} />
      <Select label="Sun" value={g.sun} onPick={pick('sun')} options={[{ value: 'Full', label: 'Most of the day' }, { value: 'Part', label: 'Part of the day' }, { value: 'Shade', label: 'Mostly shade' }]} />
      <Select label="Slope" value={g.slope} onPick={pick('slope')} options={[{ value: 'Flat', label: 'Flat' }, { value: 'Gentle', label: 'Gentle' }, { value: 'Steep', label: 'Steep' }]} />
      <Amount label="Root depth, if you know it" unit={depth.unit(s)} value={g.rootDepthCm === null ? null : depth.number(g.rootDepthCm, s)} onChange={(v) => onChange({ rootDepthCm: v === null ? null : Math.round(depth.toMetric(v, s)) })} />
      <Field label="Water need (%)" hint="Raise it if the zone dries out sooner than estimated." type="number" min={20} max={300} required value={g.needPercent || ''} onChange={(e) => onChange({ needPercent: Number(e.target.value) })} />
    </div>
  )
}
