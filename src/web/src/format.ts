import type { Program, Settings } from './api'

type Units = Pick<Settings, 'units'>

const round = (n: number, digits: number) => Number(n.toFixed(digits))

/** Everything is stored in metric. Each measure knows how to show itself, and how to read what was typed. */
const measure = (metric: string, imperial: string, factor: number, digits: [number, number]) => ({
  unit: (s: Units) => (s.units === 'Imperial' ? imperial : metric),
  number: (n: number, s: Units) => (s.units === 'Imperial' ? round(n * factor, digits[1]) : round(n, digits[0])),
  text(n: number, s: Units) {
    return `${this.number(n, s).toLocaleString()} ${this.unit(s)}`
  },
  toMetric: (n: number, s: Units) => (s.units === 'Imperial' ? n / factor : n),
})

export const rain = measure('mm', 'in', 1 / 25.4, [1, 2])
export const rainRate = measure('mm/h', 'in/h', 1 / 25.4, [1, 2])
export const speed = measure('km/h', 'mph', 0.621371, [0, 0])
export const flow = measure('L/min', 'gal/min', 0.264172, [1, 2])

export const distance = measure('km', 'mi', 1 / 1.609344, [0, 0])
export const depth = measure('cm', 'in', 1 / 2.54, [0, 0])
export const volume = measure('L', 'gal', 0.264172, [0, 0])

export const temperature = (n: number, s: Units) => `${Math.round(s.units === 'Imperial' ? n * 1.8 + 32 : n) || 0}°`

/** For typing in temperatures. */
export const degrees = {
  unit: (s: Units) => (s.units === 'Imperial' ? '°F' : '°C'),
  number: (n: number, s: Units) => round(s.units === 'Imperial' ? n * 1.8 + 32 : n, 1),
  toMetric: (n: number, s: Units) => (s.units === 'Imperial' ? (n - 32) / 1.8 : n),
}

const points = ['north', 'northeast', 'east', 'southeast', 'south', 'southwest', 'west', 'northwest']
export const compass = (degrees: number) => points[Math.round(degrees / 45) % 8]!

/** Names a WMO weather code. */
export function sky(code: number) {
  if (code === 0) return 'Clear'
  if (code <= 2) return 'Partly cloudy'
  if (code === 3) return 'Cloudy'
  if (code <= 48) return 'Fog'
  if (code <= 57) return 'Drizzle'
  if (code <= 65) return 'Rain'
  if (code <= 67) return 'Freezing rain'
  if (code <= 77) return 'Snow'
  if (code <= 82) return 'Showers'
  if (code <= 86) return 'Snow showers'
  return 'Thunderstorm'
}

/** 65 → "1:05", 3665 → "1:01:05" */
export function countdown(seconds: number) {
  const s = Math.max(0, Math.ceil(seconds))
  const two = (n: number) => String(n).padStart(2, '0')
  const hours = Math.floor(s / 3600)
  const minutes = Math.floor(s / 60) % 60
  return hours ? `${hours}:${two(minutes)}:${two(s % 60)}` : `${minutes}:${two(s % 60)}`
}

export function duration(minutes: number) {
  const hours = Math.floor(minutes / 60)
  const rest = minutes % 60
  return [hours && `${hours} h`, (rest || !hours) && `${rest} min`].filter(Boolean).join(' ')
}

type ClockSettings = Pick<Settings, 'clockFormat' | 'timeZone'>

const hourCycle = (settings: ClockSettings) => (settings.clockFormat === 'Hours12' ? 'h12' : 'h23')

export const time = (iso: string, settings: ClockSettings) =>
  new Intl.DateTimeFormat(undefined, {
    hour: 'numeric', minute: '2-digit', hourCycle: hourCycle(settings), timeZone: settings.timeZone,
  }).format(new Date(iso))

export const date = (iso: string, settings: ClockSettings) =>
  new Intl.DateTimeFormat(undefined, {
    weekday: 'long', month: 'long', day: 'numeric', timeZone: settings.timeZone,
  }).format(new Date(iso))

/** "Today", "Tomorrow", or the weekday within a week, with the time. */
export function when(iso: string, settings: ClockSettings, now = Date.now()) {
  const day = (ms: number) => new Intl.DateTimeFormat('en-CA', { timeZone: settings.timeZone }).format(ms)
  const at = Date.parse(iso)
  const name =
    day(at) === day(now) ? 'Today'
    : day(at) === day(now + 86_400_000) ? 'Tomorrow'
    : day(at) === day(now - 86_400_000) ? 'Yesterday'
    : new Intl.DateTimeFormat(undefined, { weekday: 'short', timeZone: settings.timeZone, ...(Math.abs(at - now) > 6 * 86_400_000 && { month: 'short', day: 'numeric' }) }).format(at)
  return `${name}, ${time(iso, settings)}`
}

/** "18:30:00" → "18:30" or "6:30 PM" */
export const timeOfDay = (value: string, settings: ClockSettings) =>
  time(`2000-01-01T${value.slice(0, 5)}:00Z`, { ...settings, timeZone: 'UTC' })

export const allDays = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'] as const

export function programDays(program: Pick<Program, 'days' | 'everyNDays' | 'parity'>) {
  const days =
    program.days.length === 7 ? 'Every day'
    : allDays.filter((d) => program.days.includes(d)).map((d) => d.slice(0, 3)).join(', ')
  if (!days) return 'No days chosen' // whatever the rule, it never runs
  const rule =
    program.everyNDays > 1 ? `Every ${program.everyNDays} days`
    : program.parity === 'Odd' ? 'Odd dates'
    : program.parity === 'Even' ? 'Even dates'
    : ''
  if (!rule) return days
  return program.days.length === 7 ? rule : `${rule} that fall on ${days}`
}

/** Today in the garden, moved by some days. "2026-06-01" */
export const gardenDay = (settings: Pick<Settings, 'timeZone'>, move = 0) => {
  const today = new Intl.DateTimeFormat('en-CA', { timeZone: settings.timeZone }).format(Date.now())
  return addDays(today, move)
}

export const addDays = (day: string, count: number) => new Date(Date.parse(day + 'T12:00Z') + count * 86_400_000).toISOString().slice(0, 10)

export const money = (amount: number, currency: string) => {
  try {
    return new Intl.NumberFormat(undefined, { style: 'currency', currency }).format(amount)
  } catch {
    return `${amount.toFixed(2)} ${currency}`
  }
}

/** "20% more", compared with before. Null if there is nothing to compare with. */
export function change(now: number, before: number | undefined) {
  if (!before) return null
  const percent = Math.round((now / before - 1) * 100)
  return percent === 0 ? 'the same as' : `${Math.abs(percent)}% ${percent > 0 ? 'more than' : 'less than'}`
}

/** "2026-06-01" → "Mon", in whatever the reader's language is */
export const weekday = (day: string, style: 'short' | 'long' = 'short') =>
  new Intl.DateTimeFormat(undefined, { weekday: style, timeZone: 'UTC' }).format(new Date(day + 'T12:00Z'))

export const dayAndMonth = (day: string) =>
  new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' }).format(new Date(day + 'T12:00Z'))

/** What this device suggests, for the first-start setup. */
export function deviceDefaults() {
  const options = new Intl.DateTimeFormat(undefined, { hour: 'numeric' }).resolvedOptions()
  const region = new Intl.Locale(navigator.language).maximize().region ?? ''
  return {
    timeZone: options.timeZone,
    clockFormat: options.hourCycle?.startsWith('h1') ? ('Hours12' as const) : ('Hours24' as const),
    units: ['US', 'LR', 'MM'].includes(region) ? ('Imperial' as const) : ('Metric' as const),
  }
}
