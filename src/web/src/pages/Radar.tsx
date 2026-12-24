import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { useSettings } from '../data'
import { time } from '../format'
import { Button, Card, ErrorNote, Loading } from '../ui'

const zoom = 7 // the closest that the free radar goes
const size = 256
const linkStyle = 'underline'

interface Maps { host: string; radar: { past: { time: number; path: string }[] } }

/** Where a place is on the web's usual map, counted in tiles. */
export function tileAt(latitude: number, longitude: number) {
  const count = 2 ** zoom
  const angle = (latitude * Math.PI) / 180
  return { x: ((longitude + 180) / 360) * count, y: ((1 - Math.asinh(Math.tan(angle)) / Math.PI) / 2) * count }
}

/** Rain over the last two hours. The browser fetches the pictures itself, so it's shown only to those who add it. */
export function Radar() {
  const settings = useSettings().data
  const maps = useQuery({
    queryKey: ['radar'],
    queryFn: async () => {
      const response = await fetch('https://api.rainviewer.com/public/weather-maps.json')
      if (!response.ok) throw new Error("The radar isn't answering.")
      return (await response.json()) as Maps
    },
    refetchInterval: 10 * 60_000,
  })
  const [frame, setFrame] = useState<number | null>(null)
  const frames = maps.data?.radar.past ?? []
  const last = frames.length - 1
  const playing = frame !== null
  useEffect(() => {
    if (frame === null) return
    const timer = setTimeout(() => setFrame(frame >= last ? null : frame + 1), 450)
    return () => clearTimeout(timer)
  }, [frame, last])
  if (!settings) return <Card title="Rain radar"><Loading /></Card>
  if (settings.latitude === null || settings.longitude === null)
    return <Card title="Rain radar"><p className="text-soft">Set the garden's place in <Link to="/settings" className="font-medium text-accent underline">Settings</Link> to see this.</p></Card>
  if (!maps.data) return <Card title="Rain radar">{maps.error ? <ErrorNote>The radar isn't answering.</ErrorNote> : <Loading />}</Card>
  if (last < 0) return <Card title="Rain radar"><p className="text-soft">There are no radar pictures now.</p></Card>

  const at = tileAt(settings.latitude, settings.longitude)
  const tiles = [-2, -1, 0, 1, 2].flatMap((dx) => [-1, 0, 1].map((dy) => ({ x: Math.floor(at.x) + dx, y: Math.floor(at.y) + dy }))).filter((t) => t.y >= 0 && t.y < 2 ** zoom)
  const wrap = (x: number) => (x + 2 ** zoom) % 2 ** zoom
  const place = (t: { x: number; y: number }) => ({ left: `calc(50% + ${(t.x - at.x) * size}px)`, top: `calc(50% + ${(t.y - at.y) * size}px)` })
  const shown = frames[Math.min(frame ?? last, last)]!
  return (
    <Card title="Rain radar" action={<span className="text-sm text-soft tabular-nums">{time(new Date(shown.time * 1000).toISOString(), settings)}</span>}>
      <div className="relative h-64 overflow-hidden rounded-xl bg-tint" role="img" aria-label="Map of the rain around the garden">
        {/* The map service turns away requests that don't say which site they come from. */}
        {tiles.map((t) => <img key={`${t.x} ${t.y}`} alt="" width={size} height={size} referrerPolicy="origin" className="absolute max-w-none dark:brightness-75" style={place(t)} src={`https://tile.openstreetmap.org/${zoom}/${wrap(t.x)}/${t.y}.png`} />)}
        {/* While playing, all frames stay loaded, so that none flickers. */}
        {(playing ? frames : [shown]).map((f) => tiles.map((t) => <img key={`${f.path} ${t.x} ${t.y}`} alt="" width={size} height={size} className="absolute max-w-none" style={{ ...place(t), opacity: f === shown ? 0.75 : 0 }} src={`${maps.data.host}${f.path}/${size}/${zoom}/${wrap(t.x)}/${t.y}/2/1_1.png`} />))}
        <span className="absolute top-1/2 left-1/2 size-4 -translate-1/2 rounded-full border-3 border-white bg-brand-600 shadow" />
      </div>
      <div className="mt-3 flex items-center justify-between gap-3">
        <Button disabled={playing} onClick={() => setFrame(0)}>Play</Button>
        <p className="text-right text-xs text-soft">Radar by <a className={linkStyle} href="https://www.rainviewer.com" target="_blank" rel="noreferrer">RainViewer</a>. Map © <a className={linkStyle} href="https://www.openstreetmap.org/copyright" target="_blank" rel="noreferrer">OpenStreetMap</a> contributors</p>
      </div>
    </Card>
  )
}
