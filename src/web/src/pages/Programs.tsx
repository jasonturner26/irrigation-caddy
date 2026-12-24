import { Plus, X } from 'lucide-react'
import { useState } from 'react'
import { api, type Program, type Settings, type Zone } from '../api'
import { refresh, useAction, usePrograms, useSettings, useZones } from '../data'
import { allDays, duration, programDays, timeOfDay } from '../format'
import { Button, Card, Choice, ErrorNote, Field, Loading, Minutes, Switch, ZoneBadge } from '../ui'

export function Programs() {
  const programs = usePrograms()
  const zones = useZones()
  const settings = useSettings()
  const [editing, setEditing] = useState<number | null>(null)
  const problem = programs.error ?? zones.error ?? settings.error
  if (problem) return <ErrorNote>{problem.message}</ErrorNote>
  if (!programs.data || !zones.data || !settings.data) return <Loading />
  if (!programs.data.programs) return <p className="py-10 text-center text-soft">This controller doesn't store programs.</p>

  return (
    <>
      <h1 className="text-2xl font-semibold">Programs</h1>
      <p className="text-soft">These are stored in the controller, so they run even when this app is off.</p>
      {programs.data.programs.map((program) =>
        editing === program.number ? (
          <Editor key={program.number} program={program} zones={zones.data} settings={settings.data} onClose={() => setEditing(null)} />
        ) : (
          <Summary key={program.number} program={program} zones={zones.data} settings={settings.data} onEdit={() => setEditing(program.number)} />
        ),
      )}
    </>
  )
}

const save = async (program: Program) => {
  await api.put(`/programs/${program.number}`, program)
  await refresh('programs')
}

function Summary({ program, zones, settings, onEdit }: { program: Program; zones: Zone[]; settings: Settings; onEdit: () => void }) {
  const { busy, error, run } = useAction()
  const watered = zones.filter((z) => (program.zoneMinutes[z.number - 1] ?? 0) > 0)
  const total = program.zoneMinutes.reduce((a, b) => a + b, 0)
  return (
    <Card>
      <Switch label={`Program ${program.number}`} on={program.enabled} busy={busy !== null} onChange={(enabled) => run('switch', () => save({ ...program, enabled }))} />
      <div className={`mt-2 space-y-1 ${program.enabled ? '' : 'text-soft'}`}>
        <p>{programDays(program)}, {program.startTimes.map((t) => timeOfDay(t, settings)).join(' and ')}</p>
        <p className="text-soft">
          {total ? `${watered.map((z) => `${z.name} ${duration(program.zoneMinutes[z.number - 1]!)}`).join(', ')}. ${duration(total)} in all.` : 'No zones chosen.'}
        </p>
      </div>
      <div className="mt-3 space-y-3">
        <ErrorNote>{error}</ErrorNote>
        <Button onClick={onEdit}>Edit</Button>
      </div>
    </Card>
  )
}

type Rule = 'any' | 'odd' | 'even' | 'interval'
const ruleOf = (p: Program): Rule => (p.everyNDays > 0 ? 'interval' : p.parity === 'Odd' ? 'odd' : p.parity === 'Even' ? 'even' : 'any')

function Editor({ program, zones, settings, onClose }: { program: Program; zones: Zone[]; settings: Settings; onClose: () => void }) {
  const [draft, setDraft] = useState(program)
  const { busy, error, run } = useAction()
  const change = (edit: Partial<Program>) => setDraft((d) => ({ ...d, ...edit }))
  const rule = ruleOf(draft)
  const setRule = (next: Rule) =>
    change({
      parity: next === 'odd' ? 'Odd' : next === 'even' ? 'Even' : 'Any',
      everyNDays: next === 'interval' ? Math.max(2, draft.everyNDays) : 0,
    })
  const setTime = (index: number, value: string) => change({ startTimes: draft.startTimes.map((t, i) => (i === index ? value : t)) })

  return (
    <Card title={`Program ${program.number}`}>
      <form className="space-y-5" onSubmit={async (e) => { e.preventDefault(); if (await run('save', () => save(draft))) onClose() }}>
        <Choice label="Repeat" value={rule} onPick={setRule} options={[
          { value: 'any', label: 'Every week' }, { value: 'odd', label: 'Odd dates' }, { value: 'even', label: 'Even dates' }, { value: 'interval', label: 'Every few days' },
        ]} />
        {rule === 'interval' && (
          <Field label="Days between runs" type="number" min={2} max={30} value={draft.everyNDays} onChange={(e) => change({ everyNDays: Math.max(1, Number(e.target.value)) })} />
        )}
        <fieldset>
          <legend className="mb-1 text-sm font-medium">{rule === 'any' ? 'Days' : 'Only when that falls on'}</legend>
          <div className="grid grid-cols-7 gap-1">
            {allDays.map((day) => {
              const on = draft.days.includes(day)
              return (
                <button key={day} type="button" aria-pressed={on} aria-label={day}
                  onClick={() => change({ days: on ? draft.days.filter((d) => d !== day) : [...draft.days, day] })}
                  className={`min-h-11 rounded-lg text-sm font-medium ${on ? 'bg-brand-600 text-white' : 'bg-page text-soft'}`}>
                  {day.slice(0, 2)}
                </button>
              )
            })}
          </div>
        </fieldset>
        <fieldset className="space-y-2">
          <legend className="mb-1 text-sm font-medium">Start times</legend>
          <div className="flex flex-wrap gap-2">
            {draft.startTimes.map((t, i) => (
              <div key={i} className="flex items-center rounded-xl border border-line bg-page pl-3">
                <input type="time" required aria-label={`Start time ${i + 1}`} value={t.slice(0, 5)} onChange={(e) => e.target.value && setTime(i, e.target.value + ':00')} className="min-h-11 bg-transparent text-base" />
                <button type="button" aria-label={`Remove start time ${i + 1}`} disabled={draft.startTimes.length === 1} className="grid size-11 place-items-center text-soft disabled:opacity-30"
                  onClick={() => change({ startTimes: draft.startTimes.filter((_, other) => other !== i) })}><X className="size-4" /></button>
              </div>
            ))}
            {draft.startTimes.length < 5 && (
              <Button icon={<Plus className="size-4" />} onClick={() => change({ startTimes: [...draft.startTimes, unusedTime(draft.startTimes)] })}>Add</Button>
            )}
          </div>
        </fieldset>
        <fieldset>
          <legend className="mb-1 text-sm font-medium">Zones</legend>
          <ul className="divide-y divide-line">
            {zones.filter((z) => z.inUse || draft.zoneMinutes[z.number - 1]).map((z) => (
              <li key={z.number} className="flex items-center gap-3 py-2">
                <ZoneBadge number={z.number} active={!!draft.zoneMinutes[z.number - 1]} />
                <span className="min-w-0 flex-1 break-words">{z.name}</span>
                <Minutes label={z.name} min={0} max={settings.maxRunMinutes} value={draft.zoneMinutes[z.number - 1] ?? 0}
                  onChange={(m) => change({ zoneMinutes: draft.zoneMinutes.map((old, i) => (i === z.number - 1 ? m : old)) })} />
              </li>
            ))}
          </ul>
        </fieldset>
        <Switch label="Program on" on={draft.enabled} onChange={(enabled) => change({ enabled })} />
        <ErrorNote>{error}</ErrorNote>
        <div className="flex gap-2">
          <Button type="submit" kind="main" className="flex-1" busy={busy !== null}>Save to controller</Button>
          <Button onClick={onClose} disabled={busy !== null}>Cancel</Button>
        </div>
      </form>
    </Card>
  )
}

function unusedTime(taken: string[]) {
  for (let hour = 6; ; hour++) {
    const value = `${String(hour % 24).padStart(2, '0')}:00:00`
    if (!taken.includes(value)) return value
  }
}
