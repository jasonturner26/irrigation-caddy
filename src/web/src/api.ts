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
  programsPausedUntilUtc: string | null
  /** Per 1000 litres. */
  waterPrice: number | null
  currency: string | null
}

export interface Zone {
  number: number
  name: string
  type: ZoneType
  inUse: boolean
  defaultMinutes: number
  litresPerMinute: number | null
  millimetresPerHour: number | null
  windRule: 'Usual' | 'Own' | 'None'
  ownWindLimit: number | null
  covered: boolean
  ground: Ground
}

export interface Ground {
  plant: 'Lawn' | 'Vegetables' | 'Flowers' | 'Shrubs' | 'Trees' | null
  soil: 'Sand' | 'SandyLoam' | 'Loam' | 'ClayLoam' | 'Clay'
  sun: 'Full' | 'Part' | 'Shade'
  slope: 'Flat' | 'Gentle' | 'Steep'
  rootDepthCm: number | null
  needPercent: number
}

export interface HomeAssistant {
  /** Null for off. */
  host: string | null
  port: number
  tls: boolean
  userName: string | null
  hasPassword: boolean
  topic: string
  discoveryPrefix: string
  connected: boolean
  problem: string | null
}

export interface AccessKey {
  id: string
  name: string
  mayWater: boolean
  mayChange: boolean
  createdAtUtc: string
  lastUsedAtUtc: string | null
}

/** Moisture runs from 0, as dry as plants can get it, to 1, all that the soil can hold. */
export type Soil = { zone: number } & ({ known: false } | {
  known: true
  moisture: number
  dryAt: number
  dryInDays: number | null
  minutesToFill: number
  partMinutes: number | null
  checkedAtUtc: string | null
  history: { date: string; moisture: number; rain: number; watered: number }[]
  ahead: number[]
})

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

/** In °C, km/h and mm. */
export interface Measurement {
  atUtc: string
  /** Null for the garden's own station. */
  name: string | null
  kilometres: number | null
  temperature: number | null
  wind: number | null
  gust: number | null
  rainToday: number | null
}

export interface Stations {
  useNearby: boolean
  ownPath: string | null
  nearby: Measurement | null
  own: Measurement | null
}

export interface Weather {
  measured: Measurement | null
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

export interface ReportDay {
  date: string
  zones: { zone: number; minutes: number }[]
  rain: number | null
  wind: number | null
  low: number | null
  high: number | null
}

export interface Totals {
  minutes: number
  litres: number | null
  cost: number | null
  zonesWithoutFlow: number
}

export interface Report {
  from: string
  to: string
  days: ReportDay[]
  zones: { zone: number; runs: number; minutes: number; litres: number | null; millimetres: number; depthIsTypical: boolean }[]
  total: Totals
  before: Totals | null
  saved: { programRuns: number; minutes: number; litres: number | null }
}

/** One of the controller's own programs. */
export interface ControllerProgram {
  number: number
  enabled: boolean
}

export interface ProgramZone {
  zone: number
  minutes: number
  weeklyMillimetres: number
}

export interface Program {
  id: string
  name: string
  enabled: boolean
  kind: 'Minutes' | 'WeeklyTarget' | 'ByNeed'
  /** In watering order. */
  zones: ProgramZone[]
  days: Day[]
  parity: Parity
  everyNDays: number
  countFrom: string
  startTimes: string[]
  from: string | null
  until: string | null
  pausedUntil: string | null
  keepTryingUntil: string
  useWeather: boolean
  seasonal: boolean
  rehearsal: boolean
  restSeconds: number
  /** 0 for never, -1 for what each zone's soil takes. */
  splitMinutes: number
  soakMinutes: number
}

export type Parity = 'Any' | 'Odd' | 'Even'

export interface Upcoming {
  programId: string
  programName: string
  plannedAtUtc: string
  zones: ZoneRun[]
  skipped: boolean
  outlook: 'Runs' | 'Waits' | 'Skips' | 'TooFarAhead'
  reason: string | null
}

export interface ProgramRun {
  id: string
  programId: string
  programName: string
  plannedAtUtc: string
  startedAtUtc: string | null
  byHand: boolean
  state: 'Waiting' | 'Running' | 'Done' | 'Skipped' | 'Stopped' | 'Failed' | 'Rehearsed'
  reason: string | null
  zones: { zone: number; minutes: number; minutesLeft: number; note: string | null }[]
}

export interface Rules {
  windLimit: number | null
  gustLimit: number | null
  whenWindy: 'Wait' | 'Skip'
  recentRain: number | null
  comingRain: number | null
  freeze: number | null
  waterPercent: number
  peakNeed: number
  allowedDays: Day[]
  allowedParity: Parity
  notFrom: string | null
  notUntil: string | null
}

export type AlertKind = 'ProgramStarted' | 'ProgramFinished' | 'ProgramSkipped' | 'ProgramWaiting' | 'Problem' | 'MonthlySummary'

export interface Delivery {
  ntfyServer: string
  mailHost: string | null
  mailPort: number
  mailUser: string | null
  hasMailPassword: boolean
  mailFrom: string | null
  checkInAddress: string | null
  canMail: boolean
}

export interface Alerts {
  kinds: AlertKind[]
  webAddress: string | null
  ntfyTopic: string | null
  byEmail: boolean
  devices: { name: string; endpoint: string }[]
  delivery: Delivery
}

export interface Run {
  id: string
  zoneNumber: number
  source: 'App' | 'Program' | 'ControllerProgram' | 'Elsewhere'
  programName: string | null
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
  delete: (path: string, body?: unknown) => request<void>('DELETE', path, body),
}
