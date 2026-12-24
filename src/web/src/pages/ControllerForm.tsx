import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, type ControllerInfo, type ControllerKind } from '../api'
import { useAction } from '../data'
import { Button, ErrorNote, Field, Loading, Select } from '../ui'

/** Finds a controller and, once it has answered, switches the app to it. */
export function ControllerForm({ type: startType, address: startAddress, onDone }: {
  type?: string | null
  address?: string | null
  onDone: () => Promise<unknown>
}) {
  const kinds = useQuery({ queryKey: ['controllers'], queryFn: () => api.get<ControllerKind[]>('/controllers') })
  const [type, setType] = useState(startType ?? null)
  const [address, setAddress] = useState(startAddress ?? '')
  const [found, setFound] = useState<ControllerInfo | null>(null)
  const { busy, error, run } = useAction()
  if (!kinds.data) return kinds.error ? <ErrorNote>{kinds.error.message}</ErrorNote> : <Loading />

  const kind = kinds.data.find((k) => k.type === type) ?? kinds.data[0]!
  const choice = { type: kind.type, address: kind.needsAddress ? address : null }
  const find = () => run('find', async () => setFound(await api.post<ControllerInfo>('/controller/test', choice)))
  const use = () => run('use', async () => { await api.put('/controller', choice); await onDone() })

  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void (found ? use() : find()) }}>
      <Select
        label="Kind of controller"
        value={kind.type}
        options={kinds.data.map((k) => ({ value: k.type, label: k.displayName }))}
        onPick={(value) => { setType(value); setFound(null) }}
      />
      {kind.needsAddress && (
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
      )}
      <ErrorNote>{error}</ErrorNote>
      {found && (
        <p role="status" className="rounded-xl bg-tint px-4 py-3">
          Found {found.model}{found.firmware && `, firmware ${found.firmware}`}, with {found.zoneCount} zones.
        </p>
      )}
      <Button type="submit" kind="main" busy={busy !== null} className="w-full">
        {found ? 'Use this controller' : 'Find controller'}
      </Button>
    </form>
  )
}
