import { ChevronLeft, ChevronRight, Droplet, Square } from 'lucide-react'
import { useState } from 'react'
import { api } from '../api'
import { secondsLeft, useAction, useLive, useNow, useSettings, useZones } from '../data'
import { countdown } from '../format'
import { Button, Choice, ErrorNote, Loading } from '../ui'

/** One zone at a time with large buttons, for checking heads while walking around outside. */
export function Walk() {
  const zones = useZones()
  const settings = useSettings()
  const live = useLive()
  const { busy, error, run } = useAction()
  const [index, setIndex] = useState(0)
  const [minutes, setMinutes] = useState('2')
  const active = live.data?.connection === 'Connected' ? live.data.status?.active : null
  const now = useNow(!!active)
  if (!zones.data || !settings.data || !live.data) return <Loading />

  const inUse = zones.data.filter((z) => z.inUse)
  const zone = inUse[Math.min(index, inUse.length - 1)]
  if (!zone) return <p className="py-10 text-center text-soft">No zones are in use. Turn some on in Settings.</p>

  const isOn = active?.zone === zone.number
  const water = (to: number) => {
    const next = inUse[to]!
    return run('water', async () => {
      await api.post('/runs', { zones: [{ zone: next.number, minutes: Math.min(Number(minutes), settings.data!.maxRunMinutes) }] })
      setIndex(to)
    })
  }
  const other = active && !isOn ? zones.data.find((z) => z.number === active.zone) : null

  return (
    <>
      <h1 className="text-2xl font-semibold">Walk the yard</h1>
      <p className="text-soft">Run one zone at a time and check each sprinkler as you go. Every zone stops by itself.</p>
      <section className={`rounded-3xl p-6 text-center ${isOn ? 'bg-brand-900 text-white' : 'border border-line bg-card'}`}>
        <p className={isOn ? 'text-brand-300' : 'text-soft'}>Zone {zone.number}, {inUse.indexOf(zone) + 1} of {inUse.length}</p>
        <h2 className="mt-1 text-3xl font-semibold break-words">{zone.name}</h2>
        <p className="my-6 text-6xl font-semibold tabular-nums">
          {isOn ? countdown(secondsLeft(live.data, now)) : <span className="text-soft/60">Off</span>}
        </p>
        {isOn ? (
          <Button kind="stop" className="min-h-16 w-full text-lg" icon={<Square className="size-5 fill-current" />} busy={busy === 'stop'} disabled={!!busy}
            onClick={() => run('stop', () => api.delete('/runs/current'))}>Stop</Button>
        ) : (
          <Button kind="main" className="min-h-16 w-full text-lg" icon={<Droplet className="size-5" />} busy={busy === 'water'} disabled={!!busy}
            onClick={() => water(inUse.indexOf(zone))}>Water this zone</Button>
        )}
      </section>
      {other && <p role="status" className="text-center text-soft">{other.name} is watering now.</p>}
      <ErrorNote>{error}</ErrorNote>
      <div className="flex gap-2">
        <Button className="min-h-14 flex-1" icon={<ChevronLeft />} disabled={!!busy || index === 0}
          onClick={() => (isOn ? water(index - 1) : setIndex(index - 1))}>Back</Button>
        <Button className="min-h-14 flex-1" disabled={!!busy || index >= inUse.length - 1}
          onClick={() => (isOn ? water(index + 1) : setIndex(index + 1))}>
          {isOn ? 'Water next' : 'Next'} <ChevronRight />
        </Button>
      </div>
      <Choice label="Minutes per zone" value={minutes} onPick={setMinutes} options={['1', '2', '3', '5', '10'].map((m) => ({ value: m, label: m }))} />
    </>
  )
}
