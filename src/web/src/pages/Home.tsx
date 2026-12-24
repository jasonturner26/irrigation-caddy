import { Check, Droplet } from 'lucide-react'
import { useState } from 'react'
import { api, type ZoneRun } from '../api'
import { useAction, useLive, useSettings, useZones } from '../data'
import { duration } from '../format'
import { Button, Card, ErrorNote, Loading, Minutes, Switch, ZoneBadge } from '../ui'
import { LiveCard } from './LiveCard'

export function Home() {
  const zones = useZones()
  const settings = useSettings()
  const live = useLive()
  const action = useAction()
  const [minutes, setMinutes] = useState<Record<number, number>>({})
  const [several, setSeveral] = useState(false)
  const [picked, setPicked] = useState<number[]>([])

  const problem = zones.error ?? settings.error ?? live.error
  if (!zones.data || !settings.data || !live.data) return problem ? <ErrorNote>{problem.message}</ErrorNote> : <Loading />

  const max = settings.data.maxRunMinutes
  const status = live.data.status
  const ready = live.data.connection === 'Connected' && !live.data.winterMode && !!status?.enabled && !status.rainSensorWet
  const inUse = zones.data.filter((z) => z.inUse)
  const minutesFor = (number: number) => minutes[number] ?? Math.min(max, zones.data.find((z) => z.number === number)?.defaultMinutes ?? 10)
  const start = async (name: string, runs: ZoneRun[]) => {
    const started = await action.run(name, () => api.post('/runs', { zones: runs }))
    scrollTo({ top: 0, behavior: 'smooth' }) // to the live card, or to what went wrong
    return started
  }
  const runs = picked.map((zone) => ({ zone, minutes: minutesFor(zone) }))
  const toggle = (number: number) => setPicked((all) => (all.includes(number) ? all.filter((n) => n !== number) : [...all, number]))
  const leave = () => { setSeveral(false); setPicked([]) }

  return (
    <>
      <LiveCard live={live.data} zones={zones.data} action={action} />
      <ErrorNote>{action.error}</ErrorNote>
      <Card>
        <div className="mb-2 flex items-center justify-between">
          <h1 className="text-lg font-semibold">Zones</h1>
          <button type="button" className="min-h-11 px-2 text-sm font-medium text-accent" onClick={() => (several ? leave() : setSeveral(true))}>
            {several ? 'Cancel' : 'Water several'}
          </button>
        </div>
        {several && <p className="mb-2 text-sm text-soft">They run one after another, lowest number first.</p>}
        <ul className="divide-y divide-line">
          {inUse.map((zone) => {
            const ticked = picked.includes(zone.number)
            const isActive = status?.active?.zone === zone.number
            return (
              <li key={zone.number} className="flex flex-wrap items-center gap-x-3 gap-y-2 py-3">
                <ZoneBadge number={zone.number} active={isActive} />
                <p className="min-w-0 flex-1 basis-32 font-medium break-words">
                  {zone.name}
                  {isActive && <span className="block text-sm font-normal text-accent">Watering</span>}
                </p>
                <div className="ml-auto flex items-center gap-2">
                  <Minutes label={zone.name} value={minutesFor(zone.number)} max={max} onChange={(m) => setMinutes((all) => ({ ...all, [zone.number]: m }))} />
                  {several ? (
                    <button type="button" role="checkbox" aria-checked={ticked} aria-label={`Water ${zone.name}`} onClick={() => toggle(zone.number)}
                      className={`grid size-11 place-items-center rounded-xl border-2 font-semibold ${ticked ? 'border-brand-600 bg-brand-600 text-white' : 'border-line'}`}>
                      {ticked && <Check />}
                    </button>
                  ) : (
                    <Button kind="main" className="px-3.5" aria-label={`Water ${zone.name}`} busy={action.busy === `zone${zone.number}`} disabled={!ready || !!action.busy}
                      icon={<Droplet className="size-5" />} onClick={() => start(`zone${zone.number}`, [{ zone: zone.number, minutes: minutesFor(zone.number) }])} />
                  )}
                </div>
              </li>
            )
          })}
        </ul>
        {several && (
          <Button kind="main" className="mt-3 w-full" busy={action.busy === 'several'} disabled={!ready || !!action.busy || runs.length === 0}
            onClick={async () => { if (await start('several', runs)) leave() }}>
            {runs.length ? `Water ${runs.length} ${runs.length === 1 ? 'zone' : 'zones'}, ${duration(runs.reduce((sum, r) => sum + r.minutes, 0))}` : 'Choose zones'}
          </Button>
        )}
      </Card>
      {status && live.data.connection === 'Connected' && (
        <Card>
          <Switch
            label="Controller"
            hint={status.enabled ? 'On. Its own programs run on schedule.' : 'Off. Nothing waters.'}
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
