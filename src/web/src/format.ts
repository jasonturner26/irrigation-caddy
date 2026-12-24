import type { Program, Settings } from './api'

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

/** "18:30:00" → "18:30" or "6:30 PM" */
export const timeOfDay = (value: string, settings: ClockSettings) =>
  time(`2000-01-01T${value.slice(0, 5)}:00Z`, { ...settings, timeZone: 'UTC' })

export const allDays = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'] as const

export function programDays(program: Program) {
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
