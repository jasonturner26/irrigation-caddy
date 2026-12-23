import { CloudRain, PowerOff, Snowflake, Square, StepForward, Unplug } from 'lucide-react'
import type { ReactNode } from 'react'
import { api, type Zone } from '../api'
import { secondsLeft, useNow, type Live, type useAction } from '../data'
import { countdown, duration } from '../format'
import { Button } from '../ui'

const nameOf = (zones: Zone[], number: number) => zones.find((z) => z.number === number)?.name ?? `Zone ${number}`

/** What is watering now, with the buttons to end it. */
export function LiveCard({ live, zones, action }: { live: Live; zones: Zone[]; action: ReturnType<typeof useAction> }) {
  const active = live.connection === 'Connected' ? live.status?.active : null
  const now = useNow(!!active)
  if (!active) return <Resting live={live} />

  const left = secondsLeft(live, now)
  const done = active.plannedSeconds ? Math.min(100, 100 - (left / active.plannedSeconds) * 100) : 0
  const waiting = live.status!.waiting
  return (
    <section aria-label="Watering now" className="rounded-2xl bg-brand-900 p-5 text-white">
      <p className="text-sm text-brand-300">
        Watering now{active.programNumber && `, started by program ${active.programNumber} in the controller`}
      </p>
      <div className="mt-1 flex items-baseline justify-between gap-4">
        <h2 className="min-w-0 text-2xl font-semibold break-words">{nameOf(zones, active.zone)}</h2>
        <p role="timer" className="text-4xl font-semibold tabular-nums">{countdown(left)}</p>
      </div>
      <div className="mt-3 h-2 overflow-hidden rounded-full bg-white/20">
        <div className="h-full rounded-full bg-brand-300 transition-[width] duration-500" style={{ width: `${done}%` }} />
      </div>
      {waiting.length > 0 && (
        <p className="mt-3 text-sm text-brand-100">
          Next: {waiting.map((w) => `${nameOf(zones, w.zone)} (${duration(w.minutes)})`).join(', ')}
        </p>
      )}
      <div className="mt-4 flex gap-2">
        <Button kind="stop" className="flex-1" icon={<Square className="size-4 fill-current" />} busy={action.busy === 'stop'} disabled={!!action.busy}
          onClick={() => action.run('stop', () => api.delete('/runs/current'))}>
          Stop all
        </Button>
        {waiting.length > 0 && (
          <button type="button" disabled={!!action.busy} onClick={() => action.run('skip', () => api.post('/runs/current/skip'))}
            className="inline-flex min-h-11 flex-1 items-center justify-center gap-2 rounded-xl border border-white/40 px-4 font-medium hover:bg-white/10 disabled:opacity-55">
            <StepForward className="size-4" /> Skip zone
          </button>
        )}
      </div>
    </section>
  )
}

function Resting({ live }: { live: Live }) {
  if (live.connection === 'Connecting') return <Notice title="Looking for the controller…" />
  if (live.connection !== 'Connected')
    return <Notice icon={<Unplug />} title="No contact with the controller" text={live.connectionProblem ?? undefined} bad />
  if (live.winterMode) return <Notice icon={<Snowflake />} title="Winter mode is on" text="Nothing will water until you turn it off in Settings." />
  if (!live.status!.enabled) return <Notice icon={<PowerOff />} title="The controller is off" text="Nothing will water, and its own programs won't run." />
  if (live.status!.rainSensorWet) return <Notice icon={<CloudRain />} title="The rain sensor is wet" text="The controller won't water until it dries." />
  return <Notice title="Nothing is watering" />
}

const Notice = ({ icon, title, text, bad }: { icon?: ReactNode; title: string; text?: string; bad?: boolean }) => (
  <section role="status" className={`flex items-center gap-4 rounded-2xl border p-5 ${bad ? 'border-bad/40 bg-bad/10 text-bad' : 'border-line bg-tint'}`}>
    {icon}
    <div>
      <p className="text-lg font-semibold">{title}</p>
      {text && <p className={bad ? '' : 'text-soft'}>{text}</p>}
    </div>
  </section>
)
