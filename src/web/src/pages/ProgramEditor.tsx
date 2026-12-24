import { ArrowDown, ArrowUp, Plus, Trash2, X } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api, type Parity, type Program, type ProgramZone, type Settings, type Zone } from '../api'
import { useAction } from '../data'
import { allDays, rain } from '../format'
import { Amount, Button, Card, Choice, DayPicker, ErrorNote, Field, Minutes, Select, Switch, ZoneBadge } from '../ui'

const localDay = (settings: Settings) => new Intl.DateTimeFormat('en-CA', { timeZone: settings.timeZone }).format(Date.now())

export const newProgram = (settings: Settings): Program => ({
  id: '', name: '', enabled: true, kind: 'Minutes', zones: [], days: [...allDays], parity: 'Any', everyNDays: 0, countFrom: localDay(settings),
  startTimes: ['05:00:00'], from: null, until: null, pausedUntil: null, keepTryingUntil: '21:00:00', useWeather: true, seasonal: false, rehearsal: false, restSeconds: 0, splitMinutes: 0, soakMinutes: 30,
})

type Rule = 'any' | 'odd' | 'even' | 'interval'
const ruleOf = (p: Program): Rule => (p.everyNDays > 1 ? 'interval' : p.parity === 'Odd' ? 'odd' : p.parity === 'Even' ? 'even' : 'any')
const parities: Record<Rule, Parity> = { any: 'Any', odd: 'Odd', even: 'Even', interval: 'Any' }
const typicalRate = { Spray: 40, Rotor: 12, Drip: 15, Other: 15 } // as on the server

export function ProgramEditor({ program, zones, settings, onClose, onSaved }: {
  program: Program; zones: Zone[]; settings: Settings; onClose: () => void; onSaved: () => Promise<unknown>
}) {
  const [draft, setDraft] = useState(program)
  const [deleting, setDeleting] = useState(false)
  const { busy, error, run } = useAction()
  const change = (edit: Partial<Program>) => setDraft((d) => ({ ...d, ...edit }))
  const rule = ruleOf(draft)
  const isNew = !program.id
  const byNeed = draft.kind === 'ByNeed'
  const weekly = draft.kind === 'WeeklyTarget'
  const unused = zones.filter((z) => z.inUse && !draft.zones.some((r) => r.zone === z.number))
  const add = (z: Zone) => change({ zones: [...draft.zones, { zone: z.number, minutes: Math.min(z.defaultMinutes, settings.maxRunMinutes), weeklyMillimetres: 25 }] })
  const setZone = (number: number, edit: Partial<ProgramZone>) => change({ zones: draft.zones.map((z) => (z.zone === number ? { ...z, ...edit } : z)) })
  const move = (from: number, to: number) => {
    const next = [...draft.zones]
    next.splice(to, 0, ...next.splice(from, 1))
    change({ zones: next })
  }
  const setTime = (index: number, value: string) => change({ startTimes: draft.startTimes.map((t, i) => (i === index ? value : t)) })
  const perWeek = Math.max(0.25, (draft.days.length * draft.startTimes.length) / Math.max(1, draft.everyNDays) / (draft.parity === 'Any' ? 1 : 2))
  const share = (z: ProgramZone, zone: Zone) => Math.max(1, Math.round((z.weeklyMillimetres / perWeek / (zone.millimetresPerHour ?? typicalRate[zone.type])) * 60))
  const save = () => run('save', async () => {
    if (isNew) await api.post('/programs', { ...draft, id: undefined })
    else await api.put(`/programs/${program.id}`, draft)
    await onSaved()
  })

  return (
    <Card title={isNew ? 'New program' : `Edit ${program.name}`}>
      <form className="space-y-5" onSubmit={async (e) => { e.preventDefault(); if (await save()) onClose() }}>
        <Field label="Name" required maxLength={40} value={draft.name} onChange={(e) => change({ name: e.target.value })} />
        <Choice label="How much" value={draft.kind} onPick={(kind) => change({ kind, splitMinutes: kind === 'ByNeed' && !draft.splitMinutes ? -1 : draft.splitMinutes })} options={[{ value: 'Minutes', label: 'Set minutes' }, { value: 'WeeklyTarget', label: 'Weekly amount' }, { value: 'ByNeed', label: 'When dry' }]} />
        {byNeed && <p className="text-sm text-soft">The app estimates how much water is in each zone's soil. At each start, only the zones that are getting dry run, just long enough to fill the soil up. Allow many days, so that it can choose. Tell it about plants and soil under Zones in <Link to="/settings" className="font-medium text-accent underline">Settings</Link>.</p>}
        {weekly && <p className="text-sm text-soft">The app works out the minutes. Rain and earlier watering count towards the week's amount. It goes by each zone's watering depth per hour, or a typical one if you haven't entered it in <Link to="/settings" className="font-medium text-accent underline">Settings</Link>.</p>}
        <fieldset>
          <legend className="mb-1 text-sm font-medium">Zones, in watering order</legend>
          <ol className="divide-y divide-line">
            {draft.zones.map((z, i) => {
              const zone = zones.find((x) => x.number === z.zone)
              if (!zone) return null
              const square = 'grid size-10 place-items-center text-soft hover:text-ink disabled:opacity-30'
              return (
                <li key={z.zone} className="space-y-1 py-2">
                  <div className="flex items-center gap-2">
                    <ZoneBadge number={z.zone} />
                    <span className="min-w-0 flex-1 break-words">{zone.name}</span>
                    <button type="button" className={square} aria-label={`Move ${zone.name} up`} disabled={i === 0} onClick={() => move(i, i - 1)}><ArrowUp className="size-4" /></button>
                    <button type="button" className={square} aria-label={`Move ${zone.name} down`} disabled={i === draft.zones.length - 1} onClick={() => move(i, i + 1)}><ArrowDown className="size-4" /></button>
                    <button type="button" className={square} aria-label={`Remove ${zone.name}`} onClick={() => change({ zones: draft.zones.filter((x) => x.zone !== z.zone) })}><X className="size-4" /></button>
                  </div>
                  {!byNeed && <div className="pl-11">
                    {weekly ? (
                      <Amount label={`${zone.name}, water per week`} unit={rain.unit(settings)} required value={rain.number(z.weeklyMillimetres, settings)}
                        hint={z.weeklyMillimetres > 0 ? `About ${share(z, zone)} min each time in a dry week` : undefined}
                        onChange={(v) => setZone(z.zone, { weeklyMillimetres: v === null ? 0 : rain.toMetric(v, settings) })} />
                    ) : <div className="w-fit"><Minutes label={zone.name} max={settings.maxRunMinutes} value={z.minutes} onChange={(minutes) => setZone(z.zone, { minutes })} /></div>}
                  </div>}
                </li>
              )
            })}
          </ol>
          {unused.length > 0 && (
            <div className="mt-2 flex flex-wrap gap-2">
              {unused.map((z) => <Button key={z.number} className="!px-3 text-sm" icon={<Plus className="size-4" />} onClick={() => add(z)}>{z.name}</Button>)}
              {unused.length > 1 && <Button className="!px-3 text-sm" onClick={() => change({ zones: [...draft.zones, ...unused.map((z) => ({ zone: z.number, minutes: Math.min(z.defaultMinutes, settings.maxRunMinutes), weeklyMillimetres: 25 }))] })}>Add all</Button>}
            </div>
          )}
        </fieldset>
        <Choice label="Repeat" value={rule} onPick={(next) => change({ parity: parities[next], everyNDays: next === 'interval' ? Math.max(2, draft.everyNDays) : 0, countFrom: next === 'interval' ? localDay(settings) : draft.countFrom })} options={[
          { value: 'any', label: 'Every week' }, { value: 'odd', label: 'Odd dates' }, { value: 'even', label: 'Even dates' }, { value: 'interval', label: 'Every few days' },
        ]} />
        {rule === 'interval' && (
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Run every so many days" type="number" min={2} max={60} required value={draft.everyNDays} onChange={(e) => change({ everyNDays: Math.max(2, Number(e.target.value)) })} />
            <Field label="Counting from" type="date" required value={draft.countFrom} onChange={(e) => e.target.value && change({ countFrom: e.target.value })} />
          </div>
        )}
        <DayPicker legend={rule === 'any' ? 'Days' : 'Only when that falls on'} days={draft.days} onChange={(days) => change({ days })} />
        <fieldset>
          <legend className="mb-1 text-sm font-medium">Start times</legend>
          <div className="flex flex-wrap gap-2">
            {draft.startTimes.map((t, i) => (
              <div key={i} className="flex items-center rounded-xl border border-line bg-page pl-3">
                <input type="time" required aria-label={`Start time ${i + 1}`} value={t.slice(0, 5)} onChange={(e) => e.target.value && setTime(i, e.target.value + ':00')} className="min-h-11 bg-transparent text-base" />
                <button type="button" aria-label={`Remove start time ${i + 1}`} disabled={draft.startTimes.length === 1} className="grid size-11 place-items-center text-soft disabled:opacity-30"
                  onClick={() => change({ startTimes: draft.startTimes.filter((_, other) => other !== i) })}><X className="size-4" /></button>
              </div>
            ))}
            {draft.startTimes.length < 12 && <Button icon={<Plus className="size-4" />} onClick={() => change({ startTimes: [...draft.startTimes, unusedTime(draft.startTimes)] })}>Add</Button>}
          </div>
        </fieldset>
        {draft.kind === 'Minutes' && <Switch label="Follow the seasons" hint="The minutes are for the height of summer. In cooler weeks it waters less." on={draft.seasonal} onChange={(seasonal) => change({ seasonal })} />}
        <Switch label="Watch the weather" hint="Waits or skips by your wind, rain and frost rules" on={draft.useWeather} onChange={(useWeather) => change({ useWeather })} />
        <Field label="If it has to wait, give up at" hint="A time before the start means the next day." type="time" required value={draft.keepTryingUntil.slice(0, 5)} onChange={(e) => e.target.value && change({ keepTryingUntil: e.target.value + ':00' })} />
        <details>
          <summary className="min-h-8 cursor-pointer text-sm font-medium text-accent">More options</summary>
          <div className="grid gap-4 pt-2 sm:grid-cols-2">
            <Select label="Split long runs so water sinks in" value={String(draft.splitMinutes)} onPick={(v) => change({ splitMinutes: Number(v) })} options={options([-1, 0, 3, 5, 8, 10, 15, 20, 30], draft.splitMinutes, (n) => (n < 0 ? "As each zone's soil needs" : n ? `Parts of up to ${n} min` : 'No'))} />
            {draft.splitMinutes !== 0 && <Select label="Let it sink in for" value={String(draft.soakMinutes)} onPick={(v) => change({ soakMinutes: Number(v) })} options={options([10, 20, 30, 45, 60], draft.soakMinutes, (n) => `At least ${n} min`)} />}
            <Select label="Rest between zones" value={String(draft.restSeconds)} onPick={(v) => change({ restSeconds: Number(v) })} options={options([0, 15, 30, 60, 120, 300, 600], draft.restSeconds, (n) => (n === 0 ? 'None' : n < 60 ? `${n} seconds` : `${n / 60} min`))} />
            <Field label="Paused until (optional)" type="date" value={draft.pausedUntil ?? ''} onChange={(e) => change({ pausedUntil: e.target.value || null })} />
            <Field label="First date (optional)" type="date" value={draft.from ?? ''} onChange={(e) => change({ from: e.target.value || null })} />
            <Field label="Last date (optional)" type="date" value={draft.until ?? ''} onChange={(e) => change({ until: e.target.value || null })} />
          </div>
          <div className="pt-4"><Switch label="Rehearse only" hint="Notes what it would do at each start, and waters nothing. Good for trying it beside another program." on={draft.rehearsal} onChange={(rehearsal) => change({ rehearsal })} /></div>
        </details>
        <ErrorNote>{error}</ErrorNote>
        <div className="flex gap-2">
          <Button type="submit" kind="main" className="flex-1" busy={busy === 'save'}>Save program</Button>
          <Button onClick={onClose} disabled={busy !== null}>Cancel</Button>
        </div>
        {!isNew && (deleting ? (
          <div className="flex items-center justify-between gap-2">
            <span>Delete this program?</span>
            <span className="flex gap-2">
              <Button kind="stop" busy={busy === 'delete'} onClick={async () => { if (await run('delete', async () => { await api.delete(`/programs/${program.id}`); await onSaved() })) onClose() }}>Delete</Button>
              <Button onClick={() => setDeleting(false)}>Keep</Button>
            </span>
          </div>
        ) : <button type="button" className="flex min-h-11 items-center gap-2 text-bad" onClick={() => setDeleting(true)}><Trash2 className="size-4" /> Delete program</button>)}
      </form>
    </Card>
  )
}

/** The usual picks, with the present value among them even if it isn't one. */
const options = (picks: number[], value: number, label: (n: number) => string) =>
  [...new Set([...picks, value])].sort((a, b) => a - b).map((n) => ({ value: String(n), label: label(n) }))

function unusedTime(taken: string[]) {
  for (let hour = 5; ; hour++) {
    const value = `${String(hour % 24).padStart(2, '0')}:00:00`
    if (!taken.includes(value)) return value
  }
}
