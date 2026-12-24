import { Link } from 'react-router'
import { api, type Settings, type Soil } from '../api'
import { Chart, Legend } from '../charts'
import { refresh, useAction, useSettings, useSoil, useZones } from '../data'
import { addDays, dayAndMonth, duration, rain, when } from '../format'
import { Button, Card, ErrorNote, Loading } from '../ui'
import { nameOf } from './LiveCard'

type Known = Extract<Soil, { known: true }>
const percent = (share: number) => `${Math.round(share * 100)}%`

function outlook(soil: Known) {
  if (soil.dryInDays === 0) return 'Needs water now'
  if (soil.dryInDays === null) return 'Fine for a week or more'
  return soil.dryInDays === 1 ? 'Needs water within a day' : `Needs water in about ${soil.dryInDays} days`
}

/** A bar for the water in the soil, with a mark where plants begin to suffer. */
export function Meter({ soil, name }: { soil: Soil; name: string }) {
  if (!soil.known) return <p className="flex justify-between gap-3"><span className="min-w-0 break-words">{name}</span><span className="text-soft">Unknown</span></p>
  const dry = soil.moisture <= soil.dryAt
  return (
    <div>
      <p className="flex justify-between gap-3"><span className="min-w-0 font-medium break-words">{name}</span><span className="shrink-0 tabular-nums">{percent(soil.moisture)}</span></p>
      <div className="relative my-1 h-2.5 rounded-full bg-line" role="img" aria-label={`${percent(soil.moisture)} full, dry below ${percent(soil.dryAt)}`}>
        <div className={`h-full rounded-full ${dry ? 'bg-series2' : 'bg-series1'}`} style={{ width: `${Math.max(2, soil.moisture * 100)}%` }} />
        <div className="absolute -top-0.5 h-3.5 w-0.5 bg-ink" style={{ left: `${soil.dryAt * 100}%` }} />
      </div>
      <p className="text-sm text-soft">{outlook(soil)}</p>
    </div>
  )
}

export function SoilPage() {
  const soil = useSoil()
  const zones = useZones()
  const settings = useSettings()
  const problem = soil.error ?? zones.error ?? settings.error
  if (!soil.data || !zones.data || !settings.data) return problem ? <ErrorNote>{problem.message}</ErrorNote> : <Loading />
  return (
    <>
      <h1 className="text-2xl font-semibold">Soil moisture</h1>
      <p className="text-soft">An estimate from rain, sun, wind and your watering. No sensor is needed. The mark on each bar is where plants begin to suffer. Better details about plants and soil, under Zones in <Link to="/settings" className="font-medium text-accent underline">Settings</Link>, make it better.</p>
      {soil.data.every((s) => !s.known) && <p className="rounded-xl bg-tint px-4 py-3">There is no weather to go by yet. Set the garden's place in Settings.</p>}
      {soil.data.map((s) => s.known && <ZoneSoil key={s.zone} soil={s} name={nameOf(zones.data, s.zone)} settings={settings.data} />)}
    </>
  )
}

function ZoneSoil({ soil, name, settings: s }: { soil: Known; name: string; settings: Settings }) {
  const { busy, error, run } = useAction()
  const check = (moisture: number | null) => run(String(moisture), async () => { await api.put(`/soil/${soil.zone}/reading`, { moisture }); await refresh('history', 'upcoming') })
  const past = soil.history.slice(-14)
  const today = past.at(-1)!.date
  const days = [...past.map((d) => ({ ...d, future: false })), ...soil.ahead.map((moisture, i) => ({ date: addDays(today, i + 1), moisture, rain: 0, watered: 0, future: true }))]
  const values = days.map((d) => Math.round(d.moisture * 100))
  return (
    <Card>
      <Meter soil={soil} name={name} />
      <p className="text-sm text-soft">
        {soil.minutesToFill > 0 ? `${duration(soil.minutesToFill)} would fill it up.` : 'It is full.'}
        {soil.partMinutes !== null && ` Water starts to run off after ${duration(soil.partMinutes)} at once.`}
      </p>
      <details className="mt-3">
        <summary className="min-h-8 cursor-pointer text-sm font-medium text-accent">Days before and ahead</summary>
        <Legend items={[{ label: 'Moisture (%)', color: 'bg-series1' }, { label: 'Dry below', color: 'bg-ink' }]} />
        <Chart label={`Soil moisture of ${name}`} slots={days.length} max={100} ticks={days.map((d, i) => (i % 5 === 3 ? dayAndMonth(d.date) : ''))}
          tip={(i) => <><p className="font-medium">{dayAndMonth(days[i]!.date)}{days[i]!.future && ', if nothing waters'}</p><p>{values[i]}%</p>{days[i]!.rain > 0 && <p>Rain {rain.text(days[i]!.rain, s)}</p>}{days[i]!.watered > 0 && <p>Watered {rain.text(days[i]!.watered, s)}</p>}</>}
          table={{ head: ['Day', 'Moisture', 'Rain', 'Watered'], rows: days.map((d, i) => [dayAndMonth(d.date), `${values[i]}%`, d.future ? '' : rain.text(d.rain, s), d.future ? '' : rain.text(d.watered, s)]) }}>
          {({ x, y, hover }) => (
            <>
              <line x1={x(0) - 6} x2={x(days.length - 1) + 6} y1={y(soil.dryAt * 100)} y2={y(soil.dryAt * 100)} className="stroke-ink" strokeWidth={1.5} strokeDasharray="5 4" />
              {values.map((v, i) => i > 0 && <line key={i} x1={x(i - 1)} y1={y(values[i - 1]!)} x2={x(i)} y2={y(v)} className="stroke-series1" strokeWidth={2} strokeLinecap="round" strokeDasharray={days[i]!.future ? '1 5' : undefined} />)}
              {hover !== null && <circle cx={x(hover)} cy={y(values[hover]!)} r={4.5} className="fill-series1 stroke-card" />}
            </>
          )}
        </Chart>
        <p className="text-sm text-soft">The dots are the forecast if nothing waters.</p>
      </details>
      <details className="mt-1">
        <summary className="min-h-8 cursor-pointer text-sm font-medium text-accent">I checked the soil</summary>
        <p className="mb-2 text-sm text-soft">Push a finger or a screwdriver into it. The estimate goes on from what you found.</p>
        <div className="flex flex-wrap gap-2">
          {[{ label: 'Dry', value: soil.dryAt * 0.7 }, { label: 'Just right', value: (1 + soil.dryAt) / 2 }, { label: 'Soaked', value: 1 }].map((c) => <Button key={c.label} busy={busy === String(c.value)} onClick={() => check(c.value)}>{c.label}</Button>)}
        </div>
        {soil.checkedAtUtc && <p className="mt-2 text-sm text-soft">Last checked {when(soil.checkedAtUtc, s)}. <button type="button" className="font-medium text-accent underline" onClick={() => check(null)}>Forget it</button></p>}
        <ErrorNote>{error}</ErrorNote>
      </details>
    </Card>
  )
}
