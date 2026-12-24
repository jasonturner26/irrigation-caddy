import { useInfiniteQuery } from '@tanstack/react-query'
import { NavLink } from 'react-router'
import { api, type Run } from '../api'
import { useSettings, useZones } from '../data'
import { date, duration, time } from '../format'
import { Button, Card, ErrorNote, Loading, ZoneBadge } from '../ui'

const pageSize = 50

export function History() {
  const zones = useZones()
  const settings = useSettings()
  const history = useInfiniteQuery({
    queryKey: ['history'],
    queryFn: ({ pageParam }) => api.get<Run[]>('/history' + (pageParam ? `?before=${encodeURIComponent(pageParam)}` : '')),
    initialPageParam: '',
    getNextPageParam: (page) => (page.length === pageSize ? page.at(-1)!.startedAtUtc : undefined),
  })
  const problem = history.error ?? zones.error ?? settings.error
  if (problem) return <ErrorNote>{problem.message}</ErrorNote>
  if (!history.data || !zones.data || !settings.data) return <Loading />

  const names = new Map(zones.data.map((z) => [z.number, z.name]))
  const days = Map.groupBy(history.data.pages.flat(), (run) => date(run.startedAtUtc, settings.data))
  return (
    <>
      <h1 className="text-2xl font-semibold">History</h1>
      <HistoryTabs />
      {days.size === 0 && <p className="py-10 text-center text-soft">Watering will be listed here, whoever or whatever starts it.</p>}
      {[...days].map(([day, runs]) => (
        <Card key={day} title={day}>
          <ul className="divide-y divide-line">
            {runs.map((run) => (
              <li key={run.id} className="flex items-center gap-3 py-2.5">
                <ZoneBadge number={run.zoneNumber} active={run.outcome === 'Running'} />
                <div className="min-w-0 flex-1">
                  <p className="font-medium break-words">{names.get(run.zoneNumber) ?? `Zone ${run.zoneNumber}`}</p>
                  <p className="text-sm text-soft">{startedBy(run)}</p>
                </div>
                <div className="text-right">
                  <p className="tabular-nums">{time(run.startedAtUtc, settings.data)}</p>
                  <p className="text-sm text-soft">{result(run)}</p>
                </div>
              </li>
            ))}
          </ul>
        </Card>
      ))}
      {history.hasNextPage && <Button className="w-full" busy={history.isFetchingNextPage} onClick={() => history.fetchNextPage()}>Show older</Button>}
    </>
  )
}

function startedBy(run: Run) {
  if (run.source === 'App') return `Started by ${run.startedBy}`
  if (run.source === 'Program') return run.programName ?? 'A program'
  if (run.source === 'ControllerProgram') return `Program ${run.programNumber} in the controller`
  return 'Started outside this app'
}

function result(run: Run) {
  const planned = duration(Math.round(run.plannedSeconds / 60))
  if (run.outcome === 'Running') return 'Watering now'
  if (run.outcome === 'Completed') return planned
  if (run.outcome === 'Unknown') return `Ended early, planned ${planned}`
  const seconds = (Date.parse(run.endedAtUtc!) - Date.parse(run.startedAtUtc)) / 1000
  return `Stopped after ${seconds < 60 ? `${Math.max(0, Math.round(seconds))} s` : duration(Math.round(seconds / 60))}`
}

export const HistoryTabs = () => (
  <nav aria-label="History" className="flex gap-1 rounded-xl border border-line bg-card p-1">
    {[{ to: '/history', label: 'Every run' }, { to: '/reports', label: 'Reports' }].map((t) => (
      <NavLink key={t.to} to={t.to} className="flex min-h-10 flex-1 items-center justify-center rounded-lg text-soft aria-[current=page]:bg-brand-600 aria-[current=page]:font-medium aria-[current=page]:text-white">{t.label}</NavLink>
    ))}
  </nav>
)
