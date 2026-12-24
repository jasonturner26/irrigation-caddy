import { useState } from 'react'
import { api, type ControllerInfo } from '../api'
import { useAction, useSession } from '../data'
import { Button, ErrorNote, Field } from '../ui'

/** Finds the Irrigation Caddy and, once it has answered, switches the app to it. */
export function ControllerForm({ address: startAddress, onDone }: { address?: string | null; onDone: () => Promise<unknown> }) {
  const simulator = useSession().data?.simulator
  const [address, setAddress] = useState(startAddress ?? (simulator ? 'simulator' : ''))
  const [found, setFound] = useState<ControllerInfo | null>(null)
  const { busy, error, run } = useAction()
  const find = () => run('find', async () => setFound(await api.post<ControllerInfo>('/controller/test', { address })))
  const use = () => run('use', async () => { await api.put('/controller', { address }); await onDone() })
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void (found ? use() : find()) }}>
      {simulator && <p className="rounded-xl bg-tint px-4 py-3 text-sm">This copy of the app uses a pretend controller, so any address works and no water flows.</p>}
      <Field
        label="Address on your network"
        hint="The one you type in a browser to open the controller's own page, such as 192.168.1.50."
        value={address}
        onChange={(e) => { setAddress(e.target.value); setFound(null) }}
        autoCapitalize="none"
        autoCorrect="off"
        inputMode="url"
        required
      />
      <ErrorNote>{error}</ErrorNote>
      {found && (
        <p role="status" className="rounded-xl bg-tint px-4 py-3">
          Found {found.model}{found.firmware && `, firmware ${found.firmware}`}, with {found.zoneCount} zones.
        </p>
      )}
      <Button type="submit" kind="main" busy={busy !== null} className="w-full">{found ? 'Use this controller' : 'Find controller'}</Button>
    </form>
  )
}
