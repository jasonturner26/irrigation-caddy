import { Play } from 'lucide-react'
import { useState } from 'react'
import { api, type ZoneRun } from '../api'
import { refresh, useAction, useLive, useSettings, useZones } from '../data'
import { duration } from '../format'
import { Button, Card, ErrorNote, Field, Loading, Minutes, Switch, ZoneBadge } from '../ui'
import { LiveCard, isReady } from './LiveCard'

/** Pick zones and minutes, then start. */
export function RunNow() {
  const zones = useZones()
  const settings = useSettings()
  const live = useLive()
  const action = useAction()
  const [minutes, setMinutes] = useState<Record<number, number>>({})
  const [picked, setPicked] = useState<number[]>([])
  const [naming, setNaming] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)

  const problem = zones.error ?? settings.error ?? live.error
  if (!zones.data || !settings.data || !live.data) return problem ? <ErrorNote>{problem.message}</ErrorNote> : <Loading />

  const max = settings.data.maxRunMinutes
  const status = live.data.status
  const ready = isReady(live.data)
  const inUse = zones.data.filter((z) => z.inUse)
  const minutesFor = (number: number) => minutes[number] ?? Math.min(max, zones.data.find((z) => z.number === number)?.defaultMinutes ?? 10)
  const runs = picked.map((zone) => ({ zone, minutes: minutesFor(zone) }))
  const total = runs.reduce((sum, r) => sum + r.minutes, 0)
  const start = async (name: string, list: ZoneRun[]) => {
    const started = await action.run(name, () => api.post('/runs', { zones: list }))
    scrollTo({ top: 0, behavior: 'smooth' }) // to the live card, or to what went wrong
    if (started) setPicked([])
  }
  const toggle = (number: number) => {
    setSaved(false)
    setPicked((all) => (all.includes(number) ? all.filter((n) => n !== number) : [...all, number]))
  }
  const save = async () => {
    if (await action.run('save', async () => { await api.post('/quick-starts', { name: naming, zones: runs }); await refresh('quick-starts') })) {
      setNaming(null)
      setSaved(true)
    }
  }

  return (
    <>
      <h1 className="text-2xl font-semibold">Run now</h1>
      <LiveCard live={live.data} zones={zones.data} action={action} />
      <ErrorNote>{action.error}</ErrorNote>
      <Card>
        <p className="mb-2 text-soft">Start one zone, or tick several and they run one after another in the order you tick them.</p>
        <ul className="divide-y divide-line">
          {inUse.map((zone) => {
            const place = picked.indexOf(zone.number)
            return (
              <li key={zone.number} className="flex flex-wrap items-center gap-x-3 gap-y-2 py-3">
                <button type="button" role="checkbox" aria-checked={place >= 0} aria-label={`Include ${zone.name}`} onClick={() => toggle(zone.number)}
                  className={`grid size-8 shrink-0 place-items-center rounded-lg border-2 text-sm font-semibold ${place >= 0 ? 'border-brand-600 bg-brand-600 text-white' : 'border-line'}`}>
                  {place >= 0 && place + 1}
                </button>
                <ZoneBadge number={zone.number} active={status?.active?.zone === zone.number} />
                <p className="min-w-0 flex-1 basis-28 font-medium break-words">{zone.name}</p>
                <div className="ml-auto flex items-center gap-2">
                  <Minutes label={zone.name} value={minutesFor(zone.number)} max={max} onChange={(m) => setMinutes((all) => ({ ...all, [zone.number]: m }))} />
                  <Button kind={picked.length ? 'plain' : 'main'} aria-label={`Start ${zone.name}`} busy={action.busy === `zone${zone.number}`} disabled={!ready || !!action.busy}
                    onClick={() => start(`zone${zone.number}`, [{ zone: zone.number, minutes: minutesFor(zone.number) }])}>Start</Button>
                </div>
              </li>
            )
          })}
        </ul>
        {picked.length > 0 && (
          <div className="mt-3 space-y-3">
            <Button kind="main" className="w-full" icon={<Play className="size-4 fill-current" />} busy={action.busy === 'several'} disabled={!ready || !!action.busy} onClick={() => start('several', runs)}>
              Start {picked.length} {picked.length === 1 ? 'zone' : 'zones'}, {duration(total)}
            </Button>
            {naming === null ? (
              <Button className="w-full" onClick={() => { setSaved(false); setNaming('') }}>{saved ? 'Saved to your dashboard. Save another' : 'Save as a quick start'}</Button>
            ) : (
              <form className="flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); void save() }}>
                <div className="flex-1"><Field label="Name of the quick start" value={naming} maxLength={40} onChange={(e) => setNaming(e.target.value)} autoFocus required /></div>
                <Button type="submit" busy={action.busy === 'save'}>Save</Button>
              </form>
            )}
          </div>
        )}
      </Card>
      {status && live.data.connection === 'Connected' && (
        <Card>
          <Switch
            label="Controller"
            hint={status.enabled ? 'On and ready to water.' : 'Off. Nothing waters.'}
            on={status.enabled}
            busy={action.busy === 'power'}
            disabled={!!action.busy || live.data.winterMode}
            onChange={(on) => action.run('power', () => api.put('/controller/power', { on }))}
          />
        </Card>
      )}
    </>
  )
}
