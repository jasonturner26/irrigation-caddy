import { useState } from 'react'
import { api, type Zone } from '../api'
import { refresh, useAction } from '../data'
import { Button, ErrorNote, Minutes, ZoneBadge } from '../ui'

export function ZonesForm({ zones, max, label, onDone }: { zones: Zone[]; max: number; label: string; onDone?: () => void }) {
  const [edits, setEdits] = useState(zones)
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  const change = (number: number, edit: Partial<Zone>) => {
    setSaved(false)
    setEdits((all) => all.map((z) => (z.number === number ? { ...z, ...edit } : z)))
  }
  const save = async () => {
    if (await run('save', async () => { await api.put('/zones', edits); await refresh('zones') })) {
      setSaved(true)
      onDone?.()
    }
  }
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save() }}>
      <ul className="divide-y divide-line">
        {edits.map((zone) => (
          <li key={zone.number} className="space-y-2 py-3 first:pt-0">
            <div className="flex items-center gap-3">
              <ZoneBadge number={zone.number} />
              <input
                aria-label={`Name of zone ${zone.number}`}
                value={zone.name}
                maxLength={40}
                required
                onChange={(e) => change(zone.number, { name: e.target.value })}
                className={`min-h-11 min-w-0 flex-1 rounded-xl border border-line bg-page px-3 text-base ${zone.inUse ? '' : 'text-soft'}`}
              />
            </div>
            <div className="flex items-center justify-between gap-3 pl-12">
              <label className="flex min-h-11 items-center gap-2 text-sm">
                <input type="checkbox" checked={zone.inUse} onChange={(e) => change(zone.number, { inUse: e.target.checked })} className="size-5 accent-brand-600" />
                In use
              </label>
              {zone.inUse && (
                <Minutes label={`Usual time for ${zone.name}`} value={zone.defaultMinutes} max={max} onChange={(defaultMinutes) => change(zone.number, { defaultMinutes })} />
              )}
            </div>
          </li>
        ))}
      </ul>
      <ErrorNote>{error}</ErrorNote>
      <div className="flex items-center gap-3">
        <Button type="submit" kind="main" busy={busy !== null} className="flex-1 sm:flex-none">{label}</Button>
        {saved && <span role="status" className="text-soft">Saved</span>}
      </div>
    </form>
  )
}
