import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { QueryClient, keepPreviousData, useQuery } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState } from 'react'
import {
  ApiError, api, type Alerts, type Program, type ProgramRun, type QuickStart, type Report, type Rules, type Session, type Settings, type Snapshot, type Soil, type Upcoming, type Weather, type Zone,
} from './api'

export const queryClient: QueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      retry: (count, error) => count < 2 && !(error instanceof ApiError && error.status >= 400 && error.status < 500),
    },
  },
})

queryClient.getQueryCache().subscribe((event) => {
  const error = event.query.state.error
  // Signed out elsewhere, or the password changed: go back to the sign-in page.
  if (event.type === 'updated' && error instanceof ApiError && error.status === 401) refresh('session')
})

export function refresh(...keys: string[]) {
  return Promise.all(keys.map((key) => queryClient.invalidateQueries({ queryKey: [key] })))
}

export const useSession = () => useQuery({ queryKey: ['session'], queryFn: () => api.get<Session>('/session') })
export const useSettings = () => useQuery({ queryKey: ['settings'], queryFn: () => api.get<Settings>('/settings') })
export const useZones = () => useQuery({ queryKey: ['zones'], queryFn: () => api.get<Zone[]>('/zones') })
export const usePrograms = () =>
  useQuery({ queryKey: ['programs'], queryFn: () => api.get<Program[]>('/programs') })
export const useUpcoming = () => useQuery({ queryKey: ['upcoming'], queryFn: () => api.get<Upcoming[]>('/upcoming'), refetchInterval: 60_000 })
export const useProgramRuns = () => useQuery({ queryKey: ['program-runs'], queryFn: () => api.get<ProgramRun[]>('/program-runs'), refetchInterval: 30_000 })
export const useSoil = () => useQuery({ queryKey: ['history', 'soil'], queryFn: () => api.get<Soil[]>('/soil'), refetchInterval: 10 * 60_000 })
export const useRules = () => useQuery({ queryKey: ['rules'], queryFn: () => api.get<Rules>('/rules') })
export const useAlerts = () => useQuery({ queryKey: ['alerts'], queryFn: () => api.get<Alerts>('/alerts') })

export const useWeather = () => useQuery({ queryKey: ['weather'], queryFn: () => api.get<Weather>('/weather'), refetchInterval: 5 * 60_000 })
export const useQuickStarts = () => useQuery({ queryKey: ['quick-starts'], queryFn: () => api.get<QuickStart[]>('/quick-starts') })
export const useDashboard = () =>
  useQuery({ queryKey: ['dashboard'], queryFn: () => api.get<{ widgets: string[] | null }>('/dashboard') })
/** Both dates are in the garden's time zone and count. */
export const useReport = (from: string, to: string) =>
  useQuery({ queryKey: ['history', 'report', from, to], queryFn: () => api.get<Report>(`/reports?from=${from}&to=${to}`), placeholderData: keepPreviousData })

/** A snapshot, with the end of the current zone or rest on this device's own clock. */
export type Live = Snapshot & { endsAt: number | null }

const toLive = (snapshot: Snapshot): Live => ({
  ...snapshot,
  endsAt: countsDown(snapshot) === null ? null : Date.now() + countsDown(snapshot)! * 1000,
})

function countsDown({ status, sequence }: Snapshot) {
  if (sequence?.state === 'Paused') return null
  if (sequence?.state === 'Resting') return sequence.secondsLeft
  return status?.active?.secondsLeft ?? null
}

const loadLive = async () => toLive(await api.get<Snapshot>('/status'))

export const useLive = () => useQuery({ queryKey: ['live'], queryFn: loadLive, refetchInterval: 30_000 })

/** Keeps the live query up to date while the page is open. */
export function useLiveFeed() {
  useEffect(() => {
    let closed = false
    const hub = new HubConnectionBuilder()
      .withUrl('/live')
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (c) => Math.min(1000 * 2 ** c.previousRetryCount, 15_000) })
      .configureLogging(LogLevel.None)
      .build()
    hub.on('snapshot', (snapshot: Snapshot) => {
      const before = queryClient.getQueryData<Live>(['live'])
      queryClient.setQueryData(['live'], toLive(snapshot))
      if (before?.status?.active?.zone !== snapshot.status?.active?.zone) {
        void refresh('history')
        // The server notes how a program went just after its last zone closes.
        setTimeout(() => void refresh('program-runs', 'upcoming'), 1500)
      }
    })
    hub.onreconnected(() => refresh('live'))
    const start = async () => {
      while (!closed) {
        try {
          await hub.start()
          if (closed) await hub.stop()
          return
        } catch {
          await new Promise((done) => setTimeout(done, 5000))
        }
      }
    }
    void start()
    return () => {
      closed = true
      void hub.stop()
    }
  }, [])
}

export const secondsLeft = (live: Live, now: number) =>
  live.sequence?.state === 'Paused' ? live.sequence.secondsLeft : Math.max(0, ((live.endsAt ?? now) - now) / 1000)

/** The time, updated every half second while `running`. */
export function useNow(running: boolean) {
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    if (!running) return
    setNow(Date.now())
    const timer = setInterval(() => setNow(Date.now()), 500)
    return () => clearInterval(timer)
  }, [running])
  return now
}

/** Runs one action at a time and holds its failure for showing. */
export function useAction() {
  const [busy, setBusy] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const running = useRef(false)
  const run = useCallback(async (name: string, action: () => Promise<unknown>) => {
    if (running.current) return false
    running.current = true
    setBusy(name)
    setError(null)
    try {
      await action()
      return true
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
      if (e instanceof ApiError && e.status === 401) void refresh('session')
      return false
    } finally {
      running.current = false
      setBusy(null)
    }
  }, [])
  return { busy, error, run }
}
