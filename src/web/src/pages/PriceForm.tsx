import { useState } from 'react'
import { api, type Settings } from '../api'
import { refresh, useAction } from '../data'
import { volume } from '../format'
import { Amount, Field, SaveBar } from '../ui'

export function PriceForm({ settings: s }: { settings: Settings }) {
  const [waterPrice, setPrice] = useState(s.waterPrice)
  const [currency, setCurrency] = useState(s.currency ?? '')
  const [saved, setSaved] = useState(false)
  const { busy, error, run } = useAction()
  // A price per volume converts the other way round from a volume.
  const shown = waterPrice === null ? null : Number((s.units === 'Imperial' ? waterPrice / 0.264172 : waterPrice).toFixed(3))
  return (
    <form className="space-y-4" onSubmit={async (e) => {
      e.preventDefault()
      setSaved(await run('save', async () => { await api.put('/water-price', { waterPrice, currency }); await refresh('settings', 'history') }))
    }}>
      <p className="text-soft">Reports can only count the cost of zones whose flow you have entered under Zones.</p>
      <div className="grid gap-3 sm:grid-cols-2">
        <Amount label="Price" unit={`per 1000 ${volume.unit(s)}`} value={shown} onChange={(v) => { setSaved(false); setPrice(v === null ? null : s.units === 'Imperial' ? v * 0.264172 : v) }} />
        <Field label="Currency" hint="Three letters, such as EUR" value={currency} maxLength={3} autoCapitalize="characters" required={waterPrice !== null} onChange={(e) => { setSaved(false); setCurrency(e.target.value.toUpperCase()) }} />
      </div>
      <SaveBar busy={busy !== null} saved={saved} error={error} />
    </form>
  )
}
