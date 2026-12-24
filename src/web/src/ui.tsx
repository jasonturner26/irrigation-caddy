import { ChevronDown, Loader2, Minus, Plus } from 'lucide-react'
import type { Day } from './api'
import { allDays } from './format'
import { useId, useState, type ComponentProps, type ReactNode } from 'react'

const buttonStyles = {
  main: 'bg-brand-600 text-white hover:bg-brand-700',
  plain: 'border border-line bg-card hover:bg-tint',
  stop: 'bg-[#b3261e] text-white hover:bg-[#8f1d17]',
}

export function Button({ kind = 'plain', busy, icon, className = '', children, ...rest }: ComponentProps<'button'> & {
  kind?: keyof typeof buttonStyles
  busy?: boolean
  icon?: ReactNode
}) {
  return (
    <button
      type="button"
      {...rest}
      disabled={busy || rest.disabled}
      className={`inline-flex min-h-11 items-center justify-center gap-2 rounded-xl px-4 font-medium transition-colors disabled:opacity-55 ${buttonStyles[kind]} ${className}`}
    >
      {busy ? <Loader2 className="size-5 animate-spin" aria-label="Working" /> : icon}
      {children}
    </button>
  )
}

export const Card = ({ title, action, children, className = '' }: { title?: string; action?: ReactNode; children: ReactNode; className?: string }) => (
  <section className={`rounded-2xl border border-line bg-card p-4 sm:p-5 ${className}`}>
    {title && (
      <div className="mb-3 flex items-start justify-between gap-3">
        <h2 className="text-lg font-semibold">{title}</h2>
        {action}
      </div>
    )}
    {children}
  </section>
)

/** A card that stays folded until it is needed. */
export const Fold = ({ title, hint, children }: { title: string; hint?: string; children: ReactNode }) => (
  <details className="group rounded-2xl border border-line bg-card">
    <summary className="flex min-h-14 cursor-pointer list-none items-center justify-between gap-3 px-4 py-3 sm:px-5 [&::-webkit-details-marker]:hidden">
      <span>
        <span className="block text-lg font-semibold">{title}</span>
        {hint && <span className="block text-sm break-words text-soft">{hint}</span>}
      </span>
      <ChevronDown className="size-5 shrink-0 text-soft transition-transform group-open:rotate-180" aria-hidden />
    </summary>
    <div className="px-4 pt-1 pb-4 sm:px-5 sm:pb-5">{children}</div>
  </details>
)

export const Saved = ({ when }: { when: boolean }) => (when ? <span role="status" className="text-soft">Saved</span> : null)

export const inputStyle = 'min-h-11 w-full rounded-xl border border-line bg-page px-3 text-base'

export function Field({ label, hint, ...rest }: ComponentProps<'input'> & { label: string; hint?: string }) {
  const id = useId()
  return (
    <div>
      <label htmlFor={id} className="mb-1 block text-sm font-medium">{label}</label>
      <input id={id} aria-describedby={hint ? id + 'h' : undefined} {...rest} className={inputStyle} />
      {hint && <p id={id + 'h'} className="mt-1 text-sm text-soft">{hint}</p>}
    </div>
  )
}

export function Select({ label, options, onPick, value }: {
  label: string
  value: string
  options: readonly { value: string; label: string }[]
  onPick: (value: string) => void
}) {
  const id = useId()
  return (
    <div>
      <label htmlFor={id} className="mb-1 block text-sm font-medium">{label}</label>
      <select id={id} value={value} onChange={(e) => onPick(e.target.value)} className={inputStyle}>
        {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
      </select>
    </div>
  )
}

/** A number that may be left empty. */
export function Amount({ label, unit, hint, value, signed, required, onChange }: {
  label: string
  unit: string
  hint?: string
  value: number | null
  /** Allows zero and less. */
  signed?: boolean
  required?: boolean
  onChange: (value: number | null) => void
}) {
  const [text, setText] = useState(value === null ? '' : String(value))
  return (
    <Field
      label={`${label} (${unit})`}
      inputMode={signed ? 'text' : 'decimal'}
      pattern={`${signed ? '-?' : ''}[0-9]*[.,]?[0-9]*`}
      hint={hint}
      required={required}
      title="A number"
      value={text}
      onChange={(e) => {
        setText(e.target.value)
        const number = parseFloat(e.target.value.replace(',', '.'))
        onChange(Number.isFinite(number) && (signed || number > 0) ? number : null)
      }}
    />
  )
}

export function Choice<T extends string>({ label, options, value, onPick }: {
  label: string
  value: T
  options: readonly { value: T; label: string }[]
  onPick: (value: T) => void
}) {
  const name = useId()
  return (
    <fieldset>
      <legend className="mb-1 text-sm font-medium">{label}</legend>
      <div className={`gap-1 rounded-xl border border-line bg-page p-1 ${options.length === 4 ? 'grid grid-cols-2 sm:grid-cols-4' : 'flex'}`}>
        {options.map((o) => (
          <label
            key={o.value}
            className="flex min-h-10 flex-1 cursor-pointer items-center justify-center rounded-lg px-3 text-center text-soft has-checked:bg-brand-600 has-checked:font-medium has-checked:text-white has-focus-visible:outline-2 has-focus-visible:outline-accent"
          >
            <input type="radio" name={name} className="sr-only" checked={value === o.value} onChange={() => onPick(o.value)} />
            {o.label}
          </label>
        ))}
      </div>
    </fieldset>
  )
}

export function Switch({ label, hint, on, busy, disabled, onChange }: {
  label: string
  hint?: string
  on: boolean
  busy?: boolean
  disabled?: boolean
  onChange: (on: boolean) => void
}) {
  const id = useId()
  return (
    <div className="flex items-center justify-between gap-4">
      <div>
        <p id={id} className="font-medium">{label}</p>
        {hint && <p className="text-sm text-soft">{hint}</p>}
      </div>
      <button
        type="button"
        role="switch"
        aria-checked={on}
        aria-labelledby={id}
        disabled={busy || disabled}
        onClick={() => onChange(!on)}
        className="flex h-11 shrink-0 items-center disabled:opacity-55"
      >
        <span className={`flex h-7 w-12 items-center rounded-full p-1 transition-colors ${on ? 'justify-end bg-brand-600' : 'justify-start bg-[#81938e]'}`}>
          <span className="grid size-5 place-items-center rounded-full bg-white">
            {busy && <Loader2 className="size-4 animate-spin text-brand-700" />}
          </span>
        </span>
      </button>
    </div>
  )
}

export function Minutes({ label, value, min = 1, max, onChange }: {
  label: string
  value: number
  min?: number
  max: number
  onChange: (value: number) => void
}) {
  const set = (n: number) => onChange(Math.min(max, Math.max(min, Math.round(n) || min)))
  const step = 'grid size-11 place-items-center text-soft hover:text-ink disabled:opacity-40'
  return (
    <div className="flex items-center rounded-xl border border-line bg-page">
      <button type="button" className={step} aria-label={`${label}: less`} disabled={value <= min} onClick={() => set(value - 1)}>
        <Minus className="size-4" />
      </button>
      <input
        aria-label={`${label}: minutes`}
        inputMode="numeric"
        value={value}
        onFocus={(e) => e.target.select()}
        onChange={(e) => set(Number(e.target.value.replace(/\D/g, '')))}
        className="w-8 bg-transparent text-center text-base tabular-nums"
      />
      <span className="text-sm text-soft">min</span>
      <button type="button" className={step} aria-label={`${label}: more`} disabled={value >= max} onClick={() => set(value + 1)}>
        <Plus className="size-4" />
      </button>
    </div>
  )
}

export function DayPicker({ legend, days, onChange }: { legend: string; days: Day[]; onChange: (days: Day[]) => void }) {
  return (
    <fieldset>
      <legend className="mb-1 text-sm font-medium">{legend}</legend>
      <div className="grid grid-cols-7 gap-1">
        {allDays.map((day) => {
          const on = days.includes(day)
          return (
            <button key={day} type="button" aria-pressed={on} aria-label={day} onClick={() => onChange(on ? days.filter((d) => d !== day) : [...days, day])}
              className={`min-h-11 rounded-lg text-sm font-medium ${on ? 'bg-brand-600 text-white' : 'bg-page text-soft'}`}>
              {day.slice(0, 2)}
            </button>
          )
        })}
      </div>
    </fieldset>
  )
}

/** Saves a form that has one button, and says how it went. */
export function SaveBar({ busy, saved, error, label = 'Save' }: { busy: boolean; saved: boolean; error: ReactNode; label?: string }) {
  return (
    <>
      <ErrorNote>{error}</ErrorNote>
      <div className="flex items-center gap-3">
        <Button type="submit" kind="main" busy={busy} className="flex-1 sm:flex-none">{label}</Button>
        <Saved when={saved} />
      </div>
    </>
  )
}

export const ErrorNote = ({ children }: { children: ReactNode }) =>
  children ? (
    <p role="alert" className="rounded-xl border border-bad/40 bg-bad/10 px-4 py-3 text-bad">{children}</p>
  ) : null

export const Loading = () => (
  <div className="grid place-items-center py-20 text-soft"><Loader2 className="size-7 animate-spin" aria-label="Loading" /></div>
)

export const ZoneBadge = ({ number, active }: { number: number; active?: boolean }) => (
  <span className={`grid size-9 shrink-0 place-items-center rounded-lg text-sm font-semibold tabular-nums ${active ? 'bg-brand-600 text-white' : 'bg-tint text-accent'}`}>
    {number}
  </span>
)
