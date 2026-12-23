export type Day = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday'

export interface Session {
  needsFirstUser: boolean
  user: string | null
  needsController: boolean | null
  version: string | null
}

export interface Settings {
  units: 'Metric' | 'Imperial'
  clockFormat: 'Hours24' | 'Hours12'
  timeZone: string
  maxRunMinutes: number
  winterMode: boolean
  keepControllerClockCorrect: boolean
  controllerType: string | null
  controllerAddress: string | null
}

export interface Zone {
  number: number
  name: string
  inUse: boolean
  defaultMinutes: number
}

export interface ZoneRun {
  zone: number
  minutes: number
}

export interface ActiveZone {
  zone: number
  secondsLeft: number
  plannedSeconds: number
  programNumber: number | null
}

export interface Snapshot {
  connection: 'NotSetUp' | 'Connecting' | 'Connected' | 'Lost'
  connectionProblem: string | null
  status: { enabled: boolean; rainSensorWet: boolean; active: ActiveZone | null; waiting: ZoneRun[] } | null
  winterMode: boolean
}

export interface Program {
  number: number
  enabled: boolean
  days: Day[]
  parity: 'Any' | 'Odd' | 'Even'
  everyNDays: number
  startTimes: string[]
  zoneMinutes: number[]
}

export interface Run {
  id: string
  zoneNumber: number
  source: 'App' | 'ControllerProgram' | 'Elsewhere'
  programNumber: number | null
  startedBy: string | null
  startedAtUtc: string
  plannedSeconds: number
  endedAtUtc: string | null
  outcome: 'Running' | 'Completed' | 'Stopped' | 'Unknown'
}

export interface ControllerKind {
  type: string
  displayName: string
  needsAddress: boolean
}

export interface ControllerInfo {
  model: string
  firmware: string | null
  zoneCount: number
}

export interface User {
  id: string
  name: string
}

/** A failure with a message that is fit to show. */
export class ApiError extends Error {
  readonly status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  let response: Response
  try {
    response = await fetch('/api' + path, {
      method,
      headers: { 'X-Requested-With': 'fetch', ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(0, "The app's server isn't answering. Check your connection.")
  }
  const text = await response.text()
  if (response.ok) return (text ? JSON.parse(text) : undefined) as T
  let message = 'Something went wrong. Try again.'
  if (response.status === 429) message = 'Too many tries. Wait a minute, then try again.'
  try {
    message = (JSON.parse(text) as { detail?: string }).detail ?? message
  } catch {
    // Not every failure has a body.
  }
  throw new ApiError(response.status, message)
}

export const api = {
  get: <T>(path: string) => request<T>('GET', path),
  post: <T = void>(path: string, body?: unknown) => request<T>('POST', path, body),
  put: <T = void>(path: string, body: unknown) => request<T>('PUT', path, body),
  delete: (path: string) => request<void>('DELETE', path),
}
