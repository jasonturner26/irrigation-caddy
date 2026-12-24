import { useQuery } from '@tanstack/react-query'
import { CalendarPlus, Cpu, MonitorSmartphone, Pencil, Play } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api, type ControllerProgram, type Program, type ProgramRun, type Settings, type Upcoming, type Zone } from '../api'
import { refresh, useAction, useLive, useProgramRuns, usePrograms, useSettings, useUpcoming, useZones } from '../data'
import { duration, programDays, rain, timeOfDay, when } from '../format'
import { Button, Card, ErrorNote, Fold, Loading, Switch } from '../ui'
import { isReady, nameOf } from './LiveCard'
import { ProgramEditor, newProgram } from './ProgramEditor'

const changed = () => refresh('programs', 'upcoming', 'program-runs', 'settings')

export function Programs() {
  const programs = usePrograms()
  const upcoming = useUpcoming()
  const runs = useProgramRuns()
  const zones = useZones()
  const settings = useSettings()
  const [editing, setEditing] = useState<string | null>(null)
  const problem = programs.error ?? zones.error ?? settings.error
  if (problem) return <ErrorNote>{problem.message}</ErrorNote>
  if (!programs.data || !zones.data || !settings.data) return <Loading />
  const s = settings.data
  const close = () => setEditing(null)
  const editor = (program: Program) => <ProgramEditor key={program.id} program={program} zones={zones.data} settings={s} onClose={close} onSaved={changed} />

  if (editing === 'new') return editor(newProgram(s))
  const waiting = (runs.data ?? []).filter((r) => r.state === 'Waiting')
  const past = (runs.data ?? []).filter((r) => r.state !== 'Waiting')
  return (
    <>
      <div className="flex items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold">Programs</h1>
        <Button kind="main" icon={<CalendarPlus className="size-5" />} onClick={() => setEditing('new')}>New program</Button>
      </div>
      <WhoWaters />
      {s.latitude === null && programs.data.length > 0 && (
        <p className="rounded-xl bg-tint px-4 py-3">Programs can't see the weather yet. Set the garden's place in <Link to="/settings" className="font-medium text-accent underline">Settings</Link>.</p>
      )}
      {programs.data.length === 0 && (
        <p className="py-6 text-center text-soft">No programs yet. A program waters by itself on the days you choose, and waits or skips when it is windy or wet.</p>
      )}
      {(waiting.length > 0 || !!upcoming.data?.length) && (
        <Card title="Coming up">
          {waiting.map((r) => <Waiting key={r.id} run={r} settings={s} />)}
          <UpcomingList upcoming={(upcoming.data ?? []).slice(0, 6)} settings={s} />
        </Card>
      )}
      {programs.data.map((program) => editing === program.id ? editor(program) : (
        <Summary key={program.id} program={program} zones={zones.data} settings={s} onEdit={() => setEditing(program.id)} />
      ))}
      {programs.data.length > 0 && <PauseAll settings={s} />}
      {past.length > 0 && <Fold title="What programs did" hint="And why they skipped or stopped"><Log runs={past} zones={zones.data} settings={s} /></Fold>}
    </>
  )
}

/** Says who decides and who opens the valves, and offers to take over programs left in the controller. */
function WhoWaters() {
  const own = useQuery({ queryKey: ['controller-programs'], queryFn: () => api.get<ControllerProgram[]>('/controller/programs'), staleTime: 5 * 60_000 })
  const { busy, error, run } = useAction()
  const on = own.data?.filter((p) => p.enabled) ?? []
  const parts = [
    { icon: MonitorSmartphone, title: 'This app decides', text: 'It keeps your programs, checks wind and rain, and picks the time.' },
    { icon: Cpu, title: 'The controller obeys', text: 'It opens each valve when the app says so, for the minutes the app gives.' },
  ]
  return (
    <Card title="This app runs your programs">
      <ol className="space-y-3">
        {parts.map(({ icon: Icon, title, text }) => (
          <li key={title} className="flex gap-3">
            <Icon className="mt-0.5 size-6 shrink-0 text-accent" aria-hidden />
            <p><span className="font-medium">{title}.</span> <span className="text-soft">{text}</span></p>
          </li>
        ))}
      </ol>
      {on.length > 0 ? (
        <div className="mt-4 space-y-3 rounded-xl bg-tint p-4">
          <p className="font-medium">{on.length === 1 ? 'One old program is still on inside the controller' : `${on.length} old programs are still on inside the controller`}</p>
          <p className="text-sm">The controller starts {on.length === 1 ? 'it' : 'those'} without asking the app and in any weather, on top of the programs here. Moving {on.length === 1 ? 'it copies it' : 'them copies them'} to this page and switches {on.length === 1 ? 'it' : 'them'} off in the controller.</p>
          <ErrorNote>{error}</ErrorNote>
          <Button kind="main" busy={busy !== null} onClick={() => run('import', async () => {
            try { await api.post('/programs/import') } finally { await Promise.all([changed(), refresh('controller-programs')]) }
          })}>{on.length === 1 ? 'Move it here' : 'Move them here'}</Button>
        </div>
      ) : (
        <p className="mt-3 text-sm text-soft">
          {own.data ? "The controller's own programs are off, so only this page waters by schedule." : own.error ? "Couldn't check whether the controller's own programs are off." : "Checking the controller's own programs…"} The app must be running for programs to start.
        </p>
      )}
    </Card>
  )
}

const outlooks = { Runs: 'Will run', Waits: 'Will probably wait', Skips: 'Will probably skip', TooFarAhead: 'No forecast that far yet' }

export function UpcomingList({ upcoming, settings }: { upcoming: Upcoming[]; settings: Settings }) {
  const { busy, error, run } = useAction()
  const zones = useZones().data ?? []
  const change = (u: Upcoming) => run(u.programId + u.plannedAtUtc, async () => {
    await api.post(u.skipped ? '/upcoming/unskip' : '/upcoming/skip', { programId: u.programId, plannedAtUtc: u.plannedAtUtc })
    await changed()
  })
  return (
    <>
      <ul className="divide-y divide-line">
        {upcoming.map((u) => {
          const key = u.programId + u.plannedAtUtc
          return (
            <li key={key} className="flex items-center gap-3 py-2">
              <div className="min-w-0 flex-1">
                <p className={u.skipped ? 'text-soft line-through' : 'font-medium'}>{when(u.plannedAtUtc, settings)}</p>
                <p className="text-sm break-words text-soft">
                  {u.programName}{u.zones.length > 0 && ', '}{u.zones.length === 0 ? '' : u.zones.length === 1 ? nameOf(zones, u.zones[0]!.zone) : `${u.zones.length} zones`}{u.zones.length > 0 && `, ${duration(u.zones.reduce((sum, z) => sum + z.minutes, 0))}`}
                </p>
                {!u.skipped && u.outlook !== 'Runs' && settings.latitude !== null && (
                  <p className="text-sm">{outlooks[u.outlook]}{u.reason && `: ${u.reason[0]!.toLowerCase()}${u.reason.slice(1)}`}</p>
                )}
                {u.skipped && <p className="text-sm">Skipped</p>}
              </div>
              <Button className="shrink-0 !px-3 text-sm" busy={busy === key} aria-label={`${u.skipped ? 'Bring back' : 'Skip'} ${u.programName}, ${when(u.plannedAtUtc, settings)}`} onClick={() => change(u)}>{u.skipped ? 'Bring back' : 'Skip'}</Button>
            </li>
          )
        })}
      </ul>
      <ErrorNote>{error}</ErrorNote>
    </>
  )
}

export function Waiting({ run: r, settings }: { run: ProgramRun; settings: Settings }) {
  const { busy, error, run } = useAction()
  return (
    <div className="mb-3 rounded-xl bg-tint p-3">
      <div className="flex items-center gap-3">
        <div className="min-w-0 flex-1">
          <p className="font-medium">{r.programName} is waiting</p>
          <p className="text-sm">{r.reason ? `${r.reason}.` : `Due ${when(r.plannedAtUtc, settings)}.`}</p>
        </div>
        <Button className="shrink-0 !px-3 text-sm" busy={busy !== null} onClick={() => run('skip', async () => { await api.post('/upcoming/skip', { programId: r.programId, plannedAtUtc: r.plannedAtUtc }); await changed() })}>Skip</Button>
      </div>
      <ErrorNote>{error}</ErrorNote>
    </div>
  )
}

function Summary({ program, zones, settings, onEdit }: { program: Program; zones: Zone[]; settings: Settings; onEdit: () => void }) {
  const live = useLive().data
  const { busy, error, run } = useAction()
  const weekly = program.kind === 'WeeklyTarget'
  const byNeed = program.kind === 'ByNeed'
  const total = program.zones.reduce((sum, z) => sum + z.minutes, 0)
  return (
    <Card>
      <Switch label={program.name} on={program.enabled} busy={busy === 'switch'} onChange={(enabled) => run('switch', async () => { await api.put(`/programs/${program.id}`, { ...program, enabled }); await changed() })} />
      <div className={`mt-2 space-y-1 ${program.enabled ? '' : 'text-soft'}`}>
        <p>{programDays(program)}, {program.startTimes.map((t) => timeOfDay(t, settings)).join(' and ')}</p>
        <p className="text-soft">
          {program.zones.map((z) => `${nameOf(zones, z.zone)}${byNeed ? '' : ' '}${byNeed ? '' : weekly ? rain.text(z.weeklyMillimetres, settings) : duration(z.minutes)}`).join(', ')}
          {byNeed ? '. Each runs when its soil gets dry.' : weekly ? ' a week.' : `. ${duration(total)} in all.`}
          {program.seasonal && ' Less outside summer.'}
          {program.rehearsal && ' Rehearsal only: it notes what it would do and waters nothing.'}
          {!program.useWeather && ' Waters in any weather.'}
        </p>
      </div>
      <div className="mt-3 space-y-3">
        <ErrorNote>{error}</ErrorNote>
        <div className="flex gap-2">
          <Button icon={<Play className="size-4" />} busy={busy === 'run'} disabled={!live || !isReady(live)} onClick={() => run('run', async () => { await api.post(`/programs/${program.id}/run`); await refresh('live', 'program-runs') })}>Run now</Button>
          <Button icon={<Pencil className="size-4" />} onClick={onEdit}>Edit</Button>
        </div>
      </div>
    </Card>
  )
}

function PauseAll({ settings }: { settings: Settings }) {
  const { busy, error, run } = useAction()
  const until = settings.programsPausedUntilUtc
  const paused = until !== null && Date.parse(until) > Date.now()
  const pause = (days: number | null) => run(String(days), async () => {
    await api.put('/programs-pause', { untilUtc: days === null ? null : new Date(Date.now() + days * 86_400_000).toISOString() })
    await changed()
  })
  return (
    <Card title={paused ? `All programs are paused until ${when(until, settings)}` : 'Pause all programs'}>
      <div className="flex flex-wrap gap-2">
        {paused ? <Button kind="main" busy={busy !== null} onClick={() => pause(null)}>End the pause</Button>
          : [1, 3, 7, 14].map((d) => <Button key={d} busy={busy === String(d)} onClick={() => pause(d)}>{d === 1 ? '1 day' : `${d} days`}</Button>)}
      </div>
      <ErrorNote>{error}</ErrorNote>
    </Card>
  )
}

const states = { Waiting: 'Waiting', Running: 'Watering now', Done: 'Done', Skipped: 'Skipped', Stopped: 'Ended early', Failed: 'Failed', Rehearsed: 'Rehearsed' }

const Log = ({ runs, zones, settings }: { runs: ProgramRun[]; zones: Zone[]; settings: Settings }) => (
  <ul className="divide-y divide-line">
    {runs.map((r) => (
      <li key={r.id} className="py-2.5">
        <div className="flex justify-between gap-3">
          <p className="min-w-0 font-medium break-words">{r.programName}</p>
          <p className={`shrink-0 ${r.state === 'Failed' ? 'text-bad' : ''}`}>{states[r.state]}</p>
        </div>
        <p className="text-sm text-soft">{when(r.plannedAtUtc, settings)}{r.byHand && ', started by hand'}</p>
        {r.reason && <p className="text-sm">{r.reason}</p>}
        {r.zones.filter((z) => z.note && z.note !== r.reason).map((z) => <p key={z.zone} className="text-sm">{nameOf(zones, z.zone)}: {z.note}</p>)}
      </li>
    ))}
  </ul>
)
