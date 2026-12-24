export type Day = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday'

export interface Session {
  needsFirstUser: boolean
  user: User | null
  needsController: boolean | null
  simulator: boolean
  version: string | null
}

export interface Settings {
  units: 'Metric' | 'Imperial'
  clockFormat: 'Hours24' | 'Hours12'
  timeZone: string
  maxRunMinutes: number
  winterMode: boolean
  keepControllerClockCorrect: boolean
  controllerAddress: string | null
  latitude: number | null
  longitude: number | null
  placeName: string | null
  hasOpenWeatherKey: boolean
}

export interface Zone {
  number: number
  name: string
  type: ZoneType
  inUse: boolean
  defaultMinutes: number
  litresPerMinute: number | null
  millimetresPerHour: number | null
}

export type ZoneType = 'Spray' | 'Rotor' | 'Drip' | 'Other'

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
  sequence: Sequence | null
  winterMode: boolean
  health: {
    lastContactUtc: string | null
    options: ControllerOptions | null
    clockErrorSeconds: number | null
    checkedAtUtc: string | null
  }
}

/** Zones that the app waters one after another. */
export interface Sequence {
  steps: ZoneRun[]
  /** The zone being watered or, during a rest, the one coming next. */
  index: number
  state: 'Watering' | 'Resting' | 'Paused'
  restSeconds: number
  secondsLeft: number
  startedBy: string | null
  programName: string | null
}

export interface ControllerOptions {
  masterValve: boolean
  rainSensor: boolean
  rainSensorNormallyOpen: boolean
}

export interface QuickStart {
  id: string
  name: string
  zones: ZoneRun[]
}

export interface Place {
  name: string
  region: string | null
  country: string | null
  latitude: number
  longitude: number
  timeZone: string | null
}

export interface WeatherHour {
  startUtc: string
  hours: number
  temperature: number
  rain: number
  rainChance: number | null
  wind: number
  gust: number | null
  code: number
}

export interface WeatherDay {
  date: string
  low: number
  high: number
  rain: number
  rainChance: number | null
  wind: number
  gust: number | null
  code: number
}

export interface Weather {
  hasLocation: boolean
  placeName: string | null
  problem: string | null
  warnings: { title: string; text: string | null; area: string | null; endsUtc: string | null; source: string }[]
  source: string | null
  fetchedAtUtc: string | null
  current: { temperature: number; humidity: number | null; rain: number; wind: number; gust: number | null; windDirection: number | null; code: number } | null
  hours: WeatherHour[] | null
  days: WeatherDay[] | null
}

export interface DayWatering {
  date: string
  zones: { zone: number; minutes: number }[]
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

export interface ControllerInfo {
  model: string
  firmware: string | null
  zoneCount: number
}

export interface User {
  id: string
  email: string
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
