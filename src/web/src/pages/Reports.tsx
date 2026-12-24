import { Download } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import type { Report, ReportDay, Settings, Zone } from '../api'
import { Bar, Chart, Legend } from '../charts'
import { useReport, useRules, useSettings, useZones } from '../data'
import { addDays, change, dayAndMonth, duration, gardenDay, money, rain, speed, volume } from '../format'
import { Card, Choice, ErrorNote, Field, Loading, Select } from '../ui'
import { HistoryTabs } from './History'
import { nameOf } from './LiveCard'

const periods = [
  { value: 'week', label: 'Last 7 days' }, { value: 'days', label: 'Last 30 days' }, { value: 'month', label: 'This month' },
  { value: 'last', label: 'Last month' }, { value: 'year', label: 'This year' }, { value: 'own', label: 'Other dates' },
]

function range(period: string, today: string): [string, string] {
  const month = today.slice(0, 8) + '01'
  if (period === 'week') return [addDays(today, -6), today]
  if (period === 'month') return [month, today]
  if (period === 'year') return [today.slice(0, 5) + '01-01', today]
  if (period === 'last') return [addDays(month, -1).slice(0, 8) + '01', addDays(month, -1)]
  return [addDays(today, -29), today]
}

export function Reports() {
  const settings = useSettings()
  const zones = useZones()
  const problem = settings.error ?? zones.error
  if (!settings.data || !zones.data) return problem ? <ErrorNote>{problem.message}</ErrorNote> : <Loading />
  return (
    <>
      <h1 className="text-2xl font-semibold">History</h1>
      <HistoryTabs />
      <Body settings={settings.data} zones={zones.data} />
    </>
  )
}

function Body({ settings, zones }: { settings: Settings; zones: Zone[] }) {
  const today = gardenDay(settings)
  const [period, setPeriod] = useState('days')
  const [own, setOwn] = useState(() => range('days', today))
  const [from, to] = period === 'own' ? own : range(period, today)
  const { data, error } = useReport(from, to)
  const dates = `from=${from}&to=${to}`
  const link = 'inline-flex min-h-11 items-center gap-2 font-medium text-accent underline'
  return (
    <>
      <Card>
        <Select label="Period" value={period} options={periods} onPick={(p) => { if (p === 'own') setOwn([from, to]); setPeriod(p) }} />
        {period === 'own' && (
          <div className="mt-3 grid grid-cols-2 gap-3">
            <Field label="From" type="date" value={from} max={to} onChange={(e) => e.target.value && setOwn([e.target.value, to])} />
            <Field label="To" type="date" value={to} min={from} max={today} onChange={(e) => e.target.value && setOwn([from, e.target.value])} />
          </div>
        )}
      </Card>
      <ErrorNote>{error?.message}</ErrorNote>
      {!data ? !error && <Loading /> : (
        <>
          <Summary report={data} settings={settings} />
          <Graphs report={data} settings={settings} zones={zones} />
          <ByZone report={data} settings={settings} zones={zones} />
          <Card title="For a spreadsheet">
            <a href={`/api/reports/runs.csv?${dates}`} download className={link}><Download className="size-4" aria-hidden /> Every run</a><br />
            <a href={`/api/reports/days.csv?${dates}`} download className={link}><Download className="size-4" aria-hidden /> Each day with its weather</a>
          </Card>
        </>
      )}
    </>
  )
}

const Tile = ({ label, value, children }: { label: string; value: string; children?: ReactNode }) => (
  <div className="rounded-2xl border border-line bg-card p-4">
    <p className="text-sm text-soft">{label}</p>
    <p className="text-2xl font-semibold">{value}</p>
    {children && <p className="text-sm text-soft">{children}</p>}
  </div>
)

function Summary({ report: { total, before, saved, days }, settings: s }: { report: Report; settings: Settings }) {
  const compared = change(total.minutes, before?.minutes)
  const known = days.filter((d) => d.rain !== null)
  return (
    <div className="grid grid-cols-2 gap-3">
      <Tile label="Watered for" value={duration(Math.round(total.minutes))}>{compared && `${compared} the ${days.length} days before`}</Tile>
      {total.litres !== null
        ? <Tile label="Water used" value={volume.text(total.litres, s)}>{total.cost !== null && `About ${money(total.cost, s.currency!)}. `}{total.zonesWithoutFlow > 0 && `${total.zonesWithoutFlow} ${total.zonesWithoutFlow === 1 ? 'zone has' : 'zones have'} no known flow.`}</Tile>
        : <Tile label="Water used" value="Unknown">Enter the zones' flow in <Link to="/settings" className="font-medium text-accent underline">Settings</Link></Tile>}
      <Tile label="Rain" value={known.length ? rain.text(known.reduce((sum, d) => sum + d.rain!, 0), s) : 'Unknown'}>{known.length > 0 && known.length < days.length && `Known for ${known.length} of ${days.length} days`}</Tile>
      <Tile label="Saved by the weather" value={duration(Math.round(saved.minutes))}>{saved.programRuns > 0 && `${saved.programRuns} ${saved.programRuns === 1 ? 'run was' : 'runs were'} cut or skipped${saved.litres === null ? '' : `, ${volume.text(saved.litres, s)}`}`}</Tile>
    </div>
  )
}

interface Bucket { name: string; minutes: number; litres: number; rain: number | null; wind: number | null }

/** Days up to a month, then weeks, then months. */
function buckets(days: ReportDay[], zone: number | null, flow: Map<number, number>): { unit: string; list: Bucket[] } {
  const unit = days.length <= 31 ? 'day' : days.length <= 130 ? 'week' : 'month'
  const groups = new Map<string, ReportDay[]>()
  days.forEach((d, i) => {
    const key = unit === 'day' ? d.date : unit === 'week' ? days[i - (i % 7)]!.date : d.date.slice(0, 7) + '-01'
    groups.set(key, [...(groups.get(key) ?? []), d])
  })
  const known = (values: (number | null)[], join: (list: number[]) => number) => {
    const list = values.filter((v) => v !== null)
    return list.length ? join(list) : null
  }
  return {
    unit,
    list: [...groups].map(([key, group]) => {
      const runs = group.flatMap((d) => d.zones).filter((z) => zone === null || z.zone === zone)
      return {
        name: unit === 'month' ? new Intl.DateTimeFormat(undefined, { month: 'short', timeZone: 'UTC' }).format(new Date(key + 'T12:00Z')) : dayAndMonth(key),
        minutes: runs.reduce((sum, z) => sum + z.minutes, 0),
        litres: runs.reduce((sum, z) => sum + z.minutes * (flow.get(z.zone) ?? 0), 0),
        rain: known(group.map((d) => d.rain), (l) => l.reduce((a, b) => a + b, 0)),
        wind: known(group.map((d) => d.wind), (l) => Math.max(...l)),
      }
    }),
  }
}

function Graphs({ report, settings: s, zones }: { report: Report; settings: Settings; zones: Zone[] }) {
  const [zone, setZone] = useState('all')
  const [measure, setMeasure] = useState<'minutes' | 'water'>('minutes')
  const limit = useRules().data?.windLimit ?? null
  const flow = new Map(zones.filter((z) => z.litresPerMinute !== null).map((z) => [z.number, z.litresPerMinute!]))
  const { unit, list } = buckets(report.days, zone === 'all' ? null : Number(zone), flow)
  const water = measure === 'water'
  const amounts = list.map((b) => (water ? volume.number(b.litres, s) : Math.round(b.minutes)))
  const rains = list.map((b) => (b.rain === null ? 0 : rain.number(b.rain, s)))
  const winds = list.map((b) => (b.wind === null ? null : speed.number(b.wind, s)))
  const every = Math.ceil(list.length / 6)
  const ticks = list.map((b, i) => ((list.length - 1 - i) % every === 0 ? b.name : ''))
  const text = (n: number) => (water ? `${n} ${volume.unit(s)}` : duration(n))
  const heading = unit === 'week' ? 'Week from' : unit === 'month' ? 'Month' : 'Day'
  const bars = (values: number[]) => ({ x, y, hover, band }: { x: (i: number) => number; y: (n: number) => number; hover: number | null; band: number }) =>
    values.map((v, i) => <Bar key={i} x={x(i)} y={y(v)} base={y(0)} width={Math.min(24, band - 2)} dim={hover !== null && hover !== i} />)
  const watered = report.zones.map((z) => z.zone)
  return (
    <Card title={`Watering and weather by ${unit}`}>
      <div className="space-y-3">
        <Select label="Zone" value={zone} onPick={setZone} options={[{ value: 'all', label: 'All zones' }, ...zones.filter((z) => watered.includes(z.number)).map((z) => ({ value: String(z.number), label: z.name }))]} />
        {flow.size > 0 && <Choice label="Show" value={measure} onPick={setMeasure} options={[{ value: 'minutes', label: 'Minutes' }, { value: 'water', label: 'Water' }]} />}
      </div>
      <h3 className="mt-5 mb-1 font-medium">{water ? `Water used (${volume.unit(s)})` : 'Minutes watered'}</h3>
      <Chart label={water ? 'Water used' : 'Minutes watered'} slots={list.length} max={Math.max(...amounts, 10)} ticks={ticks}
        tip={(i) => <><p className="font-medium">{list[i]!.name}</p><p>{text(amounts[i]!)}</p></>}
        table={{ head: [heading, water ? volume.unit(s) : 'Minutes'], rows: list.map((b, i) => [b.name, amounts[i]!]) }}>{bars(amounts)}</Chart>
      {list.some((b) => b.rain !== null) && (
        <>
          <h3 className="mt-5 mb-1 font-medium">Rain ({rain.unit(s)})</h3>
          <Chart label="Rain" slots={list.length} max={Math.max(...rains, rain.number(5, s))} ticks={ticks}
            tip={(i) => <><p className="font-medium">{list[i]!.name}</p><p>{list[i]!.rain === null ? 'Unknown' : `${rains[i]} ${rain.unit(s)}`}</p></>}
            table={{ head: [heading, rain.unit(s)], rows: list.map((b, i) => [b.name, b.rain === null ? 'Unknown' : rains[i]!]) }}>{bars(rains)}</Chart>
          <h3 className="mt-5 mb-1 font-medium">Strongest wind ({speed.unit(s)})</h3>
          {limit !== null && <Legend items={[{ label: 'Strongest hour', color: 'bg-series1' }, { label: `Your limit, ${speed.text(limit, s)}`, color: 'bg-ink' }]} />}
          <Chart label="Strongest wind" slots={list.length} max={Math.max(...winds.map((w) => w ?? 0), limit === null ? 10 : speed.number(limit, s))} ticks={ticks}
            tip={(i) => <><p className="font-medium">{list[i]!.name}</p><p>{winds[i] === null ? 'Unknown' : `${winds[i]} ${speed.unit(s)}`}</p></>}
            table={{ head: [heading, speed.unit(s)], rows: list.map((b, i) => [b.name, winds[i] ?? 'Unknown']) }}>
            {({ x, y, hover }) => (
              <>
                {limit !== null && <line x1={x(0) - 6} x2={x(list.length - 1) + 6} y1={y(speed.number(limit, s))} y2={y(speed.number(limit, s))} className="stroke-ink" strokeWidth={1.5} strokeDasharray="5 4" />}
                {winds.map((w, i) => w !== null && winds[i - 1] != null && <line key={i} x1={x(i - 1)} y1={y(winds[i - 1]!)} x2={x(i)} y2={y(w)} className="stroke-series1" strokeWidth={2} strokeLinecap="round" />)}
                {winds.map((w, i) => w !== null && (hover === i || list.length < 15) && <circle key={i} cx={x(i)} cy={y(w)} r={hover === i ? 4.5 : 3} className="fill-series1 stroke-card" strokeWidth={1.5} />)}
              </>
            )}
          </Chart>
        </>
      )}
    </Card>
  )
}

function ByZone({ report, settings: s, zones }: { report: Report; settings: Settings; zones: Zone[] }) {
  if (!report.zones.length) return <Card title="By zone"><p className="text-soft">Nothing watered in this time.</p></Card>
  const list = [...report.zones].sort((a, b) => b.minutes - a.minutes)
  return (
    <Card title="By zone">
      <ul className="space-y-4">
        {list.map((z) => (
          <li key={z.zone}>
            <p className="flex justify-between gap-3"><span className="min-w-0 font-medium break-words">{nameOf(zones, z.zone)}</span><span className="shrink-0 tabular-nums">{duration(Math.round(z.minutes))}</span></p>
            <div className="my-1 h-2 rounded-r bg-series1" style={{ width: `${(z.minutes / list[0]!.minutes) * 100}%` }} />
            <p className="text-sm text-soft">
              {z.runs} {z.runs === 1 ? 'run' : 'runs'}{z.litres !== null && `, ${volume.text(z.litres, s)}`}, {z.depthIsTypical && 'about '}{rain.text(z.millimetres, s)} deep
            </p>
          </li>
        ))}
      </ul>
      {list.some((z) => z.depthIsTypical) && <p className="mt-4 text-sm text-soft">"About" depths go by what is usual for the zone's type, since its own rate isn't entered.</p>}
    </Card>
  )
}
