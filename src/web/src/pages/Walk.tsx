import { ChevronLeft, ChevronRight, Pause, Play, Plus, RotateCcw, Square } from 'lucide-react'
import { useState } from 'react'
import { api } from '../api'
import { secondsLeft, useAction, useLive, useNow, useSettings, useZones } from '../data'
import { countdown, duration } from '../format'
import { Button, Card, Choice, ErrorNote, Loading, Select, ZoneBadge } from '../ui'
import { isReady, nameOf } from './LiveCard'

const rests = [0, 15, 30, 60, 120, 300, 600]

/** Large buttons for going from zone to zone outside: checking heads, adjusting them, or blowing out the pipes. */
export function Walk() {
  const zones = useZones()
  const settings = useSettings()
  const live = useLive()
  const { busy, error, run } = useAction()
  const [chosen, setChosen] = useState(0)
  const [minutes, setMinutes] = useState('2')
  const [rest, setRest] = useState('0')
  const sequence = live.data?.connection === 'Connected' ? live.data.sequence : null
  const now = useNow(!!sequence && sequence.state !== 'Paused')
  if (!zones.data || !settings.data || !live.data) return <Loading />

  const inUse = zones.data.filter((z) => z.inUse)
  if (!inUse.length) return <p className="py-10 text-center text-soft">No zones are in use. Turn some on in Settings.</p>

  // While all zones run, the screen follows the run. Otherwise it shows the zone that was chosen here.
  const several = !!sequence && sequence.steps.length > 1
  const list = several ? sequence.steps.map((s) => s.zone) : inUse.map((z) => z.number)
  const index = several ? sequence.index : Math.min(chosen, list.length - 1)
  const zone = list[index]!
  const on = !!sequence && (several || sequence.steps[0]!.zone === zone)
  const state = on ? sequence.state : null
  const each = Math.min(Number(minutes), settings.data.maxRunMinutes)
  const ready = isReady(live.data) && !busy

  const startOne = (to: number) =>
    run('one', async () => { await api.post('/runs', { zones: [{ zone: list[to], minutes: each }] }); setChosen(to) })
  const startAll = (startAt: number) =>
    run('all', () => api.post('/runs', { zones: inUse.map((z) => ({ zone: z.number, minutes: each })), restSeconds: Number(rest), startAt }))
  const go = (to: number) => {
    if (several) return run('go', () => api.post('/runs/current/go', { index: to }))
    return on ? startOne(to) : setChosen(to)
  }
  const stop = () => run('stop', async () => { await api.delete('/runs/current'); if (several) setChosen(Math.max(0, inUse.findIndex((z) => z.number === zone))) })

  const small = 'min-h-13 flex-1 !px-2'
  const label = { Watering: 'Watering', Resting: 'Resting, then', Paused: 'Paused' }
  return (
    <>
      <h1 className="text-2xl font-semibold">Walk the yard</h1>
      {!on && <p className="text-soft">Check each sprinkler as you go. Every zone stops by itself.</p>}
      <section aria-label="Current zone" className={`rounded-3xl p-5 text-center ${on ? 'bg-brand-900 text-white' : 'border border-line bg-card'}`}>
        <p className={on ? 'text-brand-300' : 'text-soft'}>{state && `${label[state]} · `}Zone {zone}, {index + 1} of {list.length}</p>
        <h2 className="mt-1 text-3xl font-semibold break-words">{nameOf(zones.data, zone)}</h2>
        {on && <p role="timer" className="mt-4 text-6xl font-semibold tabular-nums">{countdown(secondsLeft(live.data, now))}</p>}
        <div className="mt-5 grid gap-2">
          {on ? (
            <Button kind="stop" className="min-h-16 text-lg" icon={<Square className="size-5 fill-current" />} busy={busy === 'stop'} disabled={!!busy} onClick={stop}>Stop</Button>
          ) : (
            <>
              <Button kind="main" className="min-h-16 text-lg" icon={<Play className="size-5 fill-current" />} busy={busy === 'all'} disabled={!ready} onClick={() => startAll(0)}>
                Run all {inUse.length} zones
              </Button>
              <div className="flex gap-2">
                <Button className={small} busy={busy === 'one'} disabled={!ready} onClick={() => startOne(index)}>Only this zone</Button>
                {index > 0 && <Button className={small} disabled={!ready} onClick={() => startAll(index)}>All from here</Button>}
              </div>
            </>
          )}
        </div>
      </section>
      <ErrorNote>{error}</ErrorNote>
      {sequence && !on && <p role="status" className="text-center text-soft">{nameOf(zones.data, sequence.steps[sequence.index]!.zone)} is watering now.</p>}
      <div className="flex gap-2">
        <Button className={small} icon={<ChevronLeft className="size-5" />} disabled={!!busy || index === 0} onClick={() => go(index - 1)}>Back</Button>
        {on && <Button className={small} icon={<RotateCcw className="size-4" />} disabled={!!busy} onClick={() => run('go', () => api.post('/runs/current/go', { index: sequence.index }))}>Repeat</Button>}
        <Button className={small} disabled={!!busy || index >= list.length - 1} onClick={() => go(index + 1)}>Next <ChevronRight className="size-5" /></Button>
      </div>
      {on && (
        <div className="flex gap-2">
          <Button className={small} icon={state === 'Paused' ? <Play className="size-4" /> : <Pause className="size-4" />} busy={busy === 'pause'} disabled={!!busy}
            onClick={() => run('pause', () => api.post(state === 'Paused' ? '/runs/current/resume' : '/runs/current/pause'))}>{state === 'Paused' ? 'Resume' : 'Pause'}</Button>
          <Button className={small} icon={<Plus className="size-4" />} busy={busy === 'more'} disabled={!!busy || state !== 'Watering'}
            onClick={() => run('more', () => api.post('/runs/current/extend', { minutes: 2 }))}>2 minutes more</Button>
        </div>
      )}
      {!on && (
        <Card>
          <div className="space-y-4">
            <Choice label="Minutes for each zone" value={minutes} onPick={setMinutes} options={['1', '2', '3', '5', '10'].map((m) => ({ value: m, label: m }))} />
            <Select label="Rest between zones" value={rest} onPick={setRest}
              options={rests.map((s) => ({ value: String(s), label: s === 0 ? 'None' : s < 60 ? `${s} seconds` : duration(s / 60) }))} />
            {rest !== '0' && (
              <p className="rounded-xl bg-tint px-4 py-3 text-sm">
                Every valve is closed during a rest. If you are blowing out the pipes, shut off the compressor's air for that time, since it must never push against closed valves.
              </p>
            )}
          </div>
        </Card>
      )}
      <Card title="Zones">
        <ul className="-mx-2">
          {list.map((number, i) => (
            <li key={i}>
              <button type="button" disabled={!!busy} aria-current={i === index} onClick={() => i !== index && go(i)}
                className="flex min-h-12 w-full items-center gap-3 rounded-xl px-2 text-left hover:bg-tint aria-[current=true]:font-semibold">
                <ZoneBadge number={number} active={i === index} />
                <span className="min-w-0 flex-1 break-words">{nameOf(zones.data, number)}</span>
                {on && several && i < index && <span className="text-sm text-soft">Done</span>}
              </button>
            </li>
          ))}
        </ul>
      </Card>
    </>
  )
}
