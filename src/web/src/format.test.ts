import { describe, expect, it } from 'vitest'
import type { Program } from './api'
import { allDays, countdown, date, duration, programDays, timeOfDay } from './format'

const paris24 = { clockFormat: 'Hours24', timeZone: 'Europe/Paris' } as const

describe('format', () => {
  it('counts down', () => {
    expect([65, 0.2, -5, 3665].map(countdown)).toEqual(['1:05', '0:01', '0:00', '1:01:05'])
  })

  it('writes durations', () => {
    expect([0, 5, 60, 75].map(duration)).toEqual(['0 min', '5 min', '1 h', '1 h 15 min'])
  })

  it('follows the clock setting', () => {
    expect(timeOfDay('00:05:00', paris24)).toMatch(/^0?0:05$/)
    expect(timeOfDay('18:30:00', { ...paris24, clockFormat: 'Hours12' })).toMatch(/^6:30\sPM$/)
  })

  it("uses the garden's own date", () => {
    expect(date('2026-06-01T23:30:00Z', paris24)).toContain('2')
  })

  it('describes when a program runs', () => {
    const program: Program = { number: 1, enabled: true, days: ['Sunday', 'Monday'], parity: 'Any', everyNDays: 0, startTimes: [], zoneMinutes: [] }
    expect(programDays(program)).toBe('Mon, Sun')
    expect(programDays({ ...program, parity: 'Odd' })).toBe('Odd dates that fall on Mon, Sun')
    expect(programDays({ ...program, days: [...allDays], everyNDays: 3 })).toBe('Every 3 days')
    expect(programDays({ ...program, days: [], parity: 'Even' })).toBe('No days chosen')
  })
})
