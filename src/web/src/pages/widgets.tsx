import {
  Cloud, CloudDrizzle, CloudFog, CloudLightning, CloudRain, CloudSnow, CloudSun, Play, Sun, Trash2, TriangleAlert, type LucideIcon,
} from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { api, type Settings, type Weather } from '../api'
import { Bar, Chart, Legend } from '../charts'
import { refresh, useAction, useLive, useProgramRuns, useQuickStarts, useReport, useRules, useSettings, useSoil, useUpcoming, useWeather, useZones } from '../data'
import { change, compass, dayAndMonth, distance, duration, gardenDay, money, rain, sky, speed, temperature, time, volume, weekday } from '../format'
import { Button, Card, Choice, ErrorNote, Loading } from '../ui'
import { LiveCard, isReady, nameOf } from './LiveCard'
import { Radar } from './Radar'
import { Meter } from './SoilPage'
import { UpcomingList, Waiting } from './Programs'

export const widgets: Record<string, { name: string; about: string; Show: () => ReactNode }> = {
  live: { name: 'Watering now', about: 'The running zone, its time left and what comes next', Show: LiveNow },
  next: { name: 'Next runs', about: 'What your programs do next, and what the weather does to them', Show: NextRuns },
  quick: { name: 'Quick start', about: 'Your saved runs, and each zone with its usual time', Show: QuickStart },
  weather: { name: 'Weather', about: 'Now and the days ahead', Show: WeatherNow },
  wind: { name: 'Wind', about: 'Wind and gusts over the next day', Show: Wind },
  radar: { name: 'Rain radar', about: 'Rain around the garden over the last two hours. Your browser gets it from RainViewer and OpenStreetMap, who then see roughly where the garden is', Show: Radar },
  warnings: { name: 'Weather warnings', about: 'Official warnings, in Canada and the United States', Show: Warnings },
  graph: { name: 'Watering graph', about: 'Minutes watered on each day', Show: Graph },
  soil: { name: 'Soil moisture', about: 'How much water each zone\'s soil still holds', Show: SoilNow },
  use: { name: 'Water use', about: 'How much the last 30 days took, by zone, and what the weather saved', Show: WaterUse },
  health: { name: 'Controller health', about: 'Contact, clock, master valve and rain sensor', Show: Health },
}

export const usual = ['live', 'next', 'quick', 'weather', 'wind', 'soil', 'warnings', 'graph', 'use', 'health']

const icons: Record<string, LucideIcon> = {
  Clear: Sun, 'Partly cloudy': CloudSun, Cloudy: Cloud, Fog: CloudFog, Drizzle: CloudDrizzle, Rain: CloudRain, 'Freezing rain': CloudRain,
  Snow: CloudSnow, Showers: CloudRain, 'Snow showers': CloudSnow, Thunderstorm: CloudLightning,
}
function Sky({ code, className }: { code: number; className?: string }) {
  const Icon = icons[sky(code)]!
  return <Icon className={className} role="img" aria-label={sky(code)} />
}

function LiveNow() {
  const live = useLive()
  const zones = useZones()
  const action = useAction()
  if (!live.data || !zones.data) return <Loading />
  return (
    <div className="space-y-3">
      <LiveCard live={live.data} zones={zones.data} action={action} />
      <ErrorNote>{action.error}</ErrorNote>
    </div>
  )
}

function NextRuns() {
  const upcoming = useUpcoming()
  const runs = useProgramRuns()
  const settings = useSettings().data
  if (!upcoming.data || !settings) return <Card title="Next runs">{upcoming.error ? <ErrorNote>{upcoming.error.message}</ErrorNote> : <Loading />}</Card>
  const waiting = (runs.data ?? []).filter((r) => r.state === 'Waiting')
  return (
    <Card title="Next runs" action={<Link to="/programs" className="text-sm font-medium text-accent">Programs</Link>}>
      {waiting.map((r) => <Waiting key={r.id} run={r} settings={settings} />)}
      {upcoming.data.length ? <UpcomingList upcoming={upcoming.data.slice(0, 3)} settings={settings} /> : (
        <p className="text-soft">{settings.winterMode ? 'Winter mode is on.' : 'No program starts in the next seven days.'}</p>
      )}
    </Card>
  )
}

function QuickStart() {
  const live = useLive()
  const zones = useZones()
  const quick = useQuickStarts()
  const settings = useSettings()
  const { busy, error, run } = useAction()
  const [editing, setEditing] = useState(false)
  if (!live.data || !zones.data || !quick.data || !settings.data) return <Loading />
  const ready = isReady(live.data) && !busy
  const start = (key: string, list: { zone: number; minutes: number }[]) => run(key, () => api.post('/runs', { zones: list }))
  const max = settings.data.maxRunMinutes
  return (
    <Card title="Quick start" action={quick.data.length > 0 && <button type="button" className="text-sm font-medium text-accent" onClick={() => setEditing(!editing)}>{editing ? 'Done' : 'Edit'}</button>}>
      <ul className="grid grid-cols-2 gap-2">
        {quick.data.map((q) => (
          <li key={q.id}>
            {editing ? (
              <Button className="h-full w-full !justify-between text-left" busy={busy === q.id} onClick={() => run(q.id, async () => { await api.delete(`/quick-starts/${q.id}`); await refresh('quick-starts') })} aria-label={`Delete ${q.name}`}>
                {q.name}<Trash2 className="size-4 shrink-0 text-bad" />
              </Button>
            ) : (
              <Start name={q.name} minutes={q.zones.reduce((sum, z) => sum + z.minutes, 0)} detail={q.zones.length > 1 ? `${q.zones.length} zones` : undefined}
                main busy={busy === q.id} disabled={!ready} onStart={() => start(q.id, q.zones)} />
            )}
          </li>
        ))}
        {!editing && zones.data.filter((z) => z.inUse).map((z) => (
          <li key={z.number}>
            <Start name={z.name} minutes={Math.min(max, z.defaultMinutes)} busy={busy === `z${z.number}`} disabled={!ready} onStart={() => start(`z${z.number}`, [{ zone: z.number, minutes: Math.min(max, z.defaultMinutes) }])} />
          </li>
        ))}
      </ul>
      <p className="mt-3 text-sm text-soft">Tick zones in <Link to="/run" className="font-medium text-accent underline">Run now</Link> to save your own.</p>
      <ErrorNote>{error}</ErrorNote>
    </Card>
  )
}

const Start = ({ name, minutes, detail, main, busy, disabled, onStart }: {
  name: string; minutes: number; detail?: string; main?: boolean; busy: boolean; disabled: boolean; onStart: () => void
}) => (
  <Button className={`h-full w-full !justify-start !px-3 py-2 text-left ${main ? '!bg-tint' : ''}`} busy={busy} disabled={disabled} onClick={onStart} aria-label={`Start ${name}, ${duration(minutes)}`} icon={<Play className="size-4 shrink-0 text-accent" aria-hidden />}>
    <span className="min-w-0"><span className="block leading-tight break-words">{name}</span><span className="text-sm font-normal text-soft">{detail && `${detail}, `}{duration(minutes)}</span></span>
  </Button>
)

/** Hands over the weather, or explains why there is none. */
function WithWeather({ title, children }: { title: string; children: (weather: Weather & { days: NonNullable<Weather['days']>; hours: NonNullable<Weather['hours']> }, settings: Settings) => ReactNode }) {
  const weather = useWeather()
  const settings = useSettings()
  const data = weather.data
  return (
    <Card title={title}>
      {!data || !settings.data ? (weather.error ? <ErrorNote>{weather.error.message}</ErrorNote> : <Loading />)
        : !data.hasLocation ? <p className="text-soft">Set the garden's place in <Link to="/settings" className="font-medium text-accent underline">Settings</Link> to see this.</p>
        : !data.days || !data.hours ? <p className="text-soft">{data.problem ?? 'The first report is on its way.'}</p>
        : (
          <>
            {children({ ...data, days: data.days, hours: data.hours }, settings.data)}
            {data.problem && <p className="mt-3 text-sm text-bad">{data.problem} This is from {time(data.fetchedAtUtc!, settings.data)}.</p>}
          </>
        )}
    </Card>
  )
}

function WeatherNow() {
  return (
    <WithWeather title="Weather">
      {({ current, days, placeName, source, measured }, s) => (
        <>
          {current && (
            <div className="flex items-center gap-4">
              <Sky code={current.code} className="size-12 shrink-0 text-accent" />
              <p className="text-4xl font-semibold tabular-nums">{temperature(current.temperature, s)}</p>
              <p className="text-sm text-soft">
                {sky(current.code)}{current.humidity !== null && `, ${Math.round(current.humidity)}% humidity`}
                <br />Wind {speed.text(current.wind, s)}{current.windDirection !== null && ` from the ${compass(current.windDirection)}`}
              </p>
            </div>
          )}
          <ul className="mt-4 divide-y divide-line">
            {days.slice(0, 6).map((d, i) => (
              <li key={d.date} className="flex items-center gap-3 py-1.5 tabular-nums">
                <span className="w-12">{i === 0 ? 'Today' : weekday(d.date)}</span>
                <Sky code={d.code} className="size-5 text-soft" />
                <span className="flex-1 text-sm text-soft">
                  {d.rain > 0 ? rain.text(d.rain, s) : 'Dry'}{!!d.rainChance && d.rain > 0 && `, ${d.rainChance}%`}
                  {d.low <= 0 && <span className="text-bad"> Frost</span>}
                </span>
                <span className="text-soft">{temperature(d.low, s)}</span><span className="w-9 text-right font-medium">{temperature(d.high, s)}</span>
              </li>
            ))}
          </ul>
          <p className="mt-2 text-xs text-soft">{placeName && `${placeName}. `}From {source}.{measured && ` Wind now measured ${measured.name ? `at ${measured.name}, ${distance.text(measured.kilometres!, s)} away` : 'by your own station'}.`}</p>
        </>
      )}
    </WithWeather>
  )
}

function Wind() {
  const limit = useRules().data?.windLimit ?? null
  return (
    <WithWeather title="Wind">
      {({ hours, current }, s) => {
        const next = hours.slice(0, hours[0]?.hours === 3 ? 9 : 24)
        const wind = next.map((h) => speed.number(h.wind, s))
        const gusts = next.map((h) => speed.number(h.gust ?? h.wind, s))
        const line = (values: number[], x: (i: number) => number, y: (v: number) => number) => values.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('')
        const every = Math.max(1, Math.round(next.length / 6))
        return (
          <>
            {current && <p className="mb-2"><span className="text-2xl font-semibold">{speed.text(current.wind, s)}</span> <span className="text-soft">now{current.gust !== null && `, gusts of ${speed.text(current.gust, s)}`}</span></p>}
            <Legend items={[{ label: 'Wind', color: 'bg-series1' }, { label: 'Gusts', color: 'bg-series2' }]} />
            <Chart label="Wind and gusts over the next day" slots={next.length} max={Math.max(...gusts, limit === null ? 10 : speed.number(limit, s))}
              ticks={next.map((h, i) => (i % every === 0 ? time(h.startUtc, s) : ''))}
              tip={(i) => <><p className="font-medium">{time(next[i]!.startUtc, s)}</p><p>Wind {wind[i]} {speed.unit(s)}</p><p>Gusts {gusts[i]} {speed.unit(s)}</p></>}
              table={{ head: ['Time', `Wind (${speed.unit(s)})`, 'Gusts'], rows: next.map((h, i) => [time(h.startUtc, s), wind[i]!, gusts[i]!]) }}>
              {({ x, y, hover }) => (
                <g fill="none" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round">
                  {hover !== null && <line x1={x(hover)} x2={x(hover)} y1={y(0)} y2={8} className="stroke-soft" strokeWidth={1} />}
                  {limit !== null && <line x1={x(0)} x2={x(next.length - 1)} y1={y(speed.number(limit, s))} y2={y(speed.number(limit, s))} className="stroke-ink" strokeWidth={1.5} strokeDasharray="5 4" />}
                  <path d={line(gusts, x, y)} className="stroke-series2" />
                  <path d={line(wind, x, y)} className="stroke-series1" />
                  {hover !== null && <><circle cx={x(hover)} cy={y(gusts[hover]!)} r={4} className="fill-series2 stroke-card" /><circle cx={x(hover)} cy={y(wind[hover]!)} r={4} className="fill-series1 stroke-card" /></>}
                </g>
              )}
            </Chart>
            {limit !== null && <p className="mt-1 text-sm text-soft">The dashed line is your wind limit, {speed.text(limit, s)}.</p>}
          </>
        )
      }}
    </WithWeather>
  )
}

function Warnings() {
  return (
    <WithWeather title="Weather warnings">
      {({ warnings }, s) => warnings.length === 0 ? <p className="text-soft">None for your place.</p> : (
        <ul className="space-y-3">
          {warnings.map((w, i) => (
            <li key={i} className="rounded-xl border border-bad/40 bg-bad/10 p-3">
              <p className="flex items-center gap-2 font-medium text-bad"><TriangleAlert className="size-5 shrink-0" aria-hidden />{w.title}</p>
              {w.text && <details className="mt-1 text-sm"><summary className="cursor-pointer text-soft">Read it</summary><p className="mt-1 whitespace-pre-line">{w.text}</p></details>}
              <p className="mt-1 text-xs text-soft">{w.source}{w.endsUtc && `, until ${new Intl.DateTimeFormat(undefined, { weekday: 'long', timeZone: s.timeZone }).format(new Date(w.endsUtc))} ${time(w.endsUtc, s)}`}</p>
            </li>
          ))}
        </ul>
      )}
    </WithWeather>
  )
}

const lastDays = (settings: Settings | undefined, days: number): [string, string] => {
  const garden = settings ?? { timeZone: 'UTC' }
  return [gardenDay(garden, 1 - days), gardenDay(garden)]
}

function SoilNow() {
  const soil = useSoil()
  const zones = useZones().data
  if (!soil.data || !zones) return <Card title="Soil moisture">{soil.error ? <ErrorNote>{soil.error.message}</ErrorNote> : <Loading />}</Card>
  return (
    <Card title="Soil moisture" action={<Link to="/soil" className="text-sm font-medium text-accent">More</Link>}>
      {soil.data.some((s) => s.known) ? (
        <ul className="space-y-3">{soil.data.map((s) => <li key={s.zone}><Meter soil={s} name={nameOf(zones, s.zone)} /></li>)}</ul>
      ) : <p className="text-soft">This needs the garden's weather.</p>}
    </Card>
  )
}

function WaterUse() {
  const settings = useSettings().data
  const zones = useZones().data
  const report = useReport(...lastDays(settings, 30)).data
  if (!settings || !zones || !report) return <Card title="Water use"><Loading /></Card>
  const { total, before, saved } = report
  const compared = change(total.minutes, before?.minutes)
  const most = [...report.zones].sort((a, b) => b.minutes - a.minutes).slice(0, 4)
  return (
    <Card title="Water use" action={<Link to="/reports" className="text-sm font-medium text-accent">Reports</Link>}>
      <p><span className="text-2xl font-semibold">{total.litres === null ? duration(Math.round(total.minutes)) : volume.text(total.litres, settings)}</span> <span className="text-soft">in the last 30 days</span></p>
      <p className="text-sm text-soft">
        {total.litres !== null && `${duration(Math.round(total.minutes))} of watering. `}
        {total.cost !== null && `About ${money(total.cost, settings.currency!)}. `}
        {compared && `Watered ${compared} the 30 days before.`}
      </p>
      <ul className="mt-3 space-y-2">
        {most.map((z) => (
          <li key={z.zone}>
            <p className="flex justify-between gap-3 text-sm"><span className="min-w-0 truncate">{nameOf(zones, z.zone)}</span><span className="tabular-nums">{duration(Math.round(z.minutes))}</span></p>
            <div className="mt-1 h-2 rounded-r bg-series1" style={{ width: `${(z.minutes / most[0]!.minutes) * 100}%` }} />
          </li>
        ))}
      </ul>
      {saved.programRuns > 0 && <p className="mt-3 text-sm">The weather saved {duration(Math.round(saved.minutes))}{saved.litres !== null && `, or ${volume.text(saved.litres, settings)}`}.</p>}
    </Card>
  )
}

function Graph() {
  const [span, setSpan] = useState('14')
  const settings = useSettings().data
  const report = useReport(...lastDays(settings, Number(span))).data
  const days = report?.days
  const zones = useZones().data
  if (!days || !zones) return <Card title="Watering graph"><Loading /></Card>
  const totals = days.map((d) => Math.round(d.zones.reduce((sum, z) => sum + z.minutes, 0)))
  const every = Math.ceil(days.length / 7)
  return (
    <Card title="Watering graph">
      <Choice label="Minutes per day, over" value={span} onPick={setSpan} options={[{ value: '7', label: '7 days' }, { value: '14', label: '14 days' }, { value: '30', label: '30 days' }]} />
      {totals.every((t) => t === 0) ? <p className="mt-3 text-soft">Nothing has watered in this time.</p> : <div className="mt-3">
        <Chart label="Minutes watered on each day" slots={days.length} max={Math.max(...totals, 10)}
          ticks={days.map((d, i) => ((days.length - 1 - i) % every === 0 ? dayAndMonth(d.date) : ''))}
          tip={(i) => (
            <>
              <p className="font-medium">{weekday(days[i]!.date, 'long')}, {dayAndMonth(days[i]!.date)}: {duration(totals[i]!)}</p>
              {days[i]!.zones.map((z) => <p key={z.zone} className="flex justify-between gap-3"><span className="min-w-0 truncate">{nameOf(zones, z.zone)}</span><span>{Math.round(z.minutes)}</span></p>)}
            </>
          )}
          table={{ head: ['Day', 'Minutes'], rows: days.map((d, i) => [dayAndMonth(d.date), totals[i]!]) }}>
          {({ x, y, hover, band }) => totals.map((t, i) => <Bar key={i} x={x(i)} y={y(t)} base={y(0)} width={Math.min(24, band - 2)} dim={hover !== null && hover !== i} />)}
        </Chart>
      </div>}
    </Card>
  )
}

function Health() {
  const live = useLive().data
  const settings = useSettings().data
  if (!live || !settings) return <Card title="Controller health"><Loading /></Card>
  const { health, connection, status } = live
  const off = health.clockErrorSeconds === null ? null : Math.abs(health.clockErrorSeconds)
  const rows: [string, string, boolean?][] = [
    ['Contact', connection === 'Connected' ? 'Good' : health.lastContactUtc ? `Lost since ${time(health.lastContactUtc, settings)}` : 'None', connection !== 'Connected'],
    ['Switched', status ? (status.enabled ? 'On' : 'Off') : 'Unknown'],
    ['Clock', off === null ? 'Not checked yet' : off <= 30 ? 'Right' : `Out by ${off < 7200 ? duration(Math.round(off / 60)) : `${Math.round(off / 3600)} hours`}`, off !== null && off > 30],
    ['Master valve', health.options ? (health.options.masterValve ? 'Opens with every zone' : 'Not used') : 'Unknown'],
    ['Rain sensor', health.options ? (health.options.rainSensor ? (status?.rainSensorWet ? 'Wet' : 'Dry') : 'Not used') : 'Unknown'],
  ]
  return (
    <Card title="Controller health">
      <dl className="divide-y divide-line">
        {rows.map(([name, value, bad]) => (
          <div key={name} className="flex justify-between gap-4 py-2"><dt className="text-soft">{name}</dt><dd className={`text-right ${bad ? 'font-medium text-bad' : ''}`}>{value}</dd></div>
        ))}
      </dl>
    </Card>
  )
}
