import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, type Measurement, type Settings, type Stations } from '../api'
import { refresh, useAction } from '../data'
import { distance, rain, speed, temperature, when } from '../format'
import { Button, ErrorNote, Loading, Switch } from '../ui'

export function StationsForm({ settings: s }: { settings: Settings }) {
  const stations = useQuery({ queryKey: ['stations'], queryFn: () => api.get<Stations>('/stations'), refetchInterval: 30_000 })
  const { busy, error, run } = useAction()
  const [ending, setEnding] = useState(false)
  if (!stations.data) return stations.error ? <ErrorNote>{stations.error.message}</ErrorNote> : <Loading />
  const { useNearby, nearby, own, ownPath } = stations.data
  const act = (key: string, action: () => Promise<unknown>) => run(key, async () => { await action(); setEnding(false); await refresh('stations', 'weather', 'upcoming') })
  const row = 'flex justify-between gap-3 border-b border-line py-2'
  return (
    <div className="space-y-6">
      <div className="space-y-2">
        <Switch label="Measured wind from the nearest airport" hint="Programs then go by real instruments instead of an estimate. Airports report about once an hour. Within 60 km." on={useNearby} busy={busy === 'nearby'}
          onChange={(on) => act('nearby', () => api.put('/stations', { useNearby: on }))} />
        {useNearby && <p className="text-sm">{nearby ? <>{nearby.name}, {distance.text(nearby.kilometres!, s)} away: <Reading m={nearby} s={s} /></> : <span className="text-soft">No airport near the garden has a fresh report.</span>}</p>}
      </div>
      <div className="space-y-3">
        <h3 className="font-medium">Your own weather station</h3>
        <p className="text-sm text-soft">Stations from Ecowitt, Froggit, Ambient Weather and others can send their reports straight to this app. Its rain and wind then replace the estimates.</p>
        {ownPath ? (
          <>
            <p className="text-sm">In the station's app, look for “Customized” or “Custom server” and enter:</p>
            <dl className="text-sm">
              <div className={row}><dt>Protocol</dt><dd className="font-medium">Ecowitt</dd></div>
              <div className={row}><dt>Server</dt><dd className="font-medium break-all">{location.hostname}</dd></div>
              <div className={row}><dt>Path</dt><dd className="font-medium break-all select-all">{ownPath}</dd></div>
              <div className={row}><dt>Port</dt><dd className="font-medium">{location.port || (location.protocol === 'https:' ? '443' : '80')}</dd></div>
            </dl>
            <p className="text-sm text-soft">Most stations can't use HTTPS, so give them this app's address at home. For Ambient Weather, choose its own protocol and add a question mark to the path.</p>
            <p role="status" className="rounded-xl bg-tint px-4 py-3">{own ? <>Last report: <Reading m={own} s={s} /></> : 'No report yet.'}</p>
            {ending ? (
              <div className="flex gap-2">
                <Button kind="stop" busy={busy === 'end'} onClick={() => act('end', () => api.delete('/stations/own'))}>Disconnect it</Button>
                <Button onClick={() => setEnding(false)}>Keep it</Button>
              </div>
            ) : <Button onClick={() => setEnding(true)}>Disconnect the station</Button>}
          </>
        ) : <Button busy={busy === 'own'} onClick={() => act('own', () => api.post('/stations/own'))}>Connect a station</Button>}
      </div>
      <ErrorNote>{error}</ErrorNote>
    </div>
  )
}

const Reading = ({ m, s }: { m: Measurement; s: Settings }) => (
  <>
    {[m.wind !== null && `wind ${speed.text(m.wind, s)}`, m.gust !== null && `gusts ${speed.text(m.gust, s)}`, m.temperature !== null && temperature(m.temperature, s), m.rainToday !== null && `${rain.text(m.rainToday, s)} of rain today`].filter(Boolean).join(', ')}
    <span className="text-soft"> ({when(m.atUtc, s)})</span>
  </>
)
