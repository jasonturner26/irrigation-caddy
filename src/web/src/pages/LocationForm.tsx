import { LocateFixed, MapPin } from 'lucide-react'
import { useState } from 'react'
import { api, type Place, type Settings } from '../api'
import { refresh, useAction } from '../data'
import { Button, Choice, ErrorNote, Field } from '../ui'

type Way = 'town' | 'coordinates'

/** Where the garden is, which is all that the weather needs. It is sent only to the weather services. */
export function LocationForm({ settings, setsTimeZone, onDone }: { settings: Settings; setsTimeZone?: boolean; onDone?: () => void }) {
  const [way, setWay] = useState<Way>('town')
  const [name, setName] = useState('')
  const [found, setFound] = useState<Place[] | null>(null)
  const [latitude, setLatitude] = useState(settings.latitude?.toString() ?? '')
  const [longitude, setLongitude] = useState(settings.longitude?.toString() ?? '')
  const { busy, error, run } = useAction()

  const save = (key: string, place: { latitude: number; longitude: number; name: string | null; timeZone?: string | null }) =>
    run(key, async () => {
      await api.put('/location', place)
      await refresh('settings', 'weather')
      setFound(null)
      onDone?.()
    })
  const search = () => run('search', async () => setFound(await api.get<Place[]>(`/places?name=${encodeURIComponent(name)}`)))
  const locate = () =>
    run('locate', async () => {
      const { coords } = await new Promise<GeolocationPosition>((done, fail) =>
        navigator.geolocation.getCurrentPosition(done, () => fail(new Error("This device didn't share its location.")), { timeout: 15_000 }))
      setLatitude(coords.latitude.toFixed(3))
      setLongitude(coords.longitude.toFixed(3))
    })
  const full = (place: Place) => [place.name, place.region, place.country].filter(Boolean).join(', ')

  return (
    <div className="space-y-4">
      {settings.latitude !== null && (
        <p className="flex items-center gap-2"><MapPin className="size-5 shrink-0 text-accent" aria-hidden />{settings.placeName ?? `${settings.latitude}, ${settings.longitude}`}</p>
      )}
      <Choice<Way> label="Find the garden by" value={way} onPick={setWay} options={[{ value: 'town', label: 'Town' }, { value: 'coordinates', label: 'Coordinates' }]} />
      {way === 'town' ? (
        <>
          <form className="flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); void search() }}>
            <div className="flex-1"><Field label="Town or postal code" value={name} onChange={(e) => setName(e.target.value)} minLength={2} required /></div>
            <Button type="submit" busy={busy === 'search'} disabled={!!busy}>Search</Button>
          </form>
          {found?.length === 0 && <p role="status" className="text-soft">Nothing found. Try the nearest larger town, or use coordinates.</p>}
          {!!found?.length && (
            <ul className="divide-y divide-line rounded-xl border border-line">
              {found.map((place) => (
                <li key={`${place.latitude},${place.longitude}`}>
                  <button type="button" disabled={!!busy} className="min-h-12 w-full px-3 py-2 text-left hover:bg-tint"
                    onClick={() => save('pick', { ...place, name: full(place), timeZone: setsTimeZone ? place.timeZone : null })}>
                    <span className="block font-medium">{place.name}</span>
                    <span className="block text-sm text-soft">{[place.region, place.country].filter(Boolean).join(', ')}</span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </>
      ) : (
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void save('save', { latitude: Number(latitude), longitude: Number(longitude), name: null }) }}>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Latitude" type="number" step="any" min={-90} max={90} placeholder="51.5" value={latitude} onChange={(e) => setLatitude(e.target.value)} required />
            <Field label="Longitude" type="number" step="any" min={-180} max={180} placeholder="-0.12" value={longitude} onChange={(e) => setLongitude(e.target.value)} required />
          </div>
          <div className="flex flex-wrap gap-2">
            {/* Browsers offer this only over HTTPS. */}
            {isSecureContext && <Button icon={<LocateFixed className="size-5" />} busy={busy === 'locate'} disabled={!!busy} onClick={locate}>Use where I am</Button>}
            <Button type="submit" kind="main" busy={busy === 'save'} disabled={!!busy}>Save place</Button>
          </div>
        </form>
      )}
      <ErrorNote>{error}</ErrorNote>
    </div>
  )
}
