import { useQueryClient } from '@tanstack/react-query'
import { ArrowDown, ArrowUp, Pencil, Plus, X } from 'lucide-react'
import { useState } from 'react'
import { api } from '../api'
import { useAction, useDashboard } from '../data'
import { Button, Card, ErrorNote, Loading } from '../ui'
import { usual, widgets } from './widgets'

/** The first page. Each person chooses their own widgets and their order. */
export function Dashboard() {
  const dashboard = useDashboard()
  const cache = useQueryClient()
  const [draft, setDraft] = useState<string[] | null>(null)
  const { busy, error, run } = useAction()
  if (!dashboard.data) return dashboard.error ? <ErrorNote>{dashboard.error.message}</ErrorNote> : <Loading />
  const shown = (dashboard.data.widgets ?? usual).filter((id) => id in widgets) // a widget may be gone after an update

  if (!draft)
    return (
      <>
        <div className="flex items-center justify-between">
          <h1 className="text-2xl font-semibold">Dashboard</h1>
          <Button className="!px-3 text-sm" icon={<Pencil className="size-4" />} onClick={() => setDraft(shown)}>Change</Button>
        </div>
        {!shown.length && <p className="py-10 text-center text-soft">Nothing here yet. Choose Change to add widgets.</p>}
        <div className="gap-4 space-y-4 md:columns-2 md:space-y-0">
          {shown.map((id) => {
            const { Show } = widgets[id]!
            return <div key={id} className="break-inside-avoid md:pb-4"><Show /></div>
          })}
        </div>
      </>
    )

  const move = (from: number, to: number) => {
    const next = [...draft]
    next.splice(to, 0, ...next.splice(from, 1))
    setDraft(next)
  }
  const save = async () => {
    const saved = await run('save', () => api.put('/dashboard', { widgets: draft }))
    if (!saved) return
    cache.setQueryData(['dashboard'], { widgets: draft })
    setDraft(null)
  }
  const unused = Object.keys(widgets).filter((id) => !draft.includes(id))
  const square = 'grid size-11 place-items-center rounded-xl text-soft hover:text-ink disabled:opacity-30'
  return (
    <div className="mx-auto max-w-xl space-y-4">
      <h1 className="text-2xl font-semibold">Change your dashboard</h1>
      <p className="text-soft">Only you see this layout.</p>
      <Card title="Shown">
        <ol className="divide-y divide-line">
          {draft.map((id, i) => (
            <li key={id} className="flex items-center">
              <span className="flex-1 font-medium">{widgets[id]!.name}</span>
              <button type="button" className={square} aria-label={`Move ${widgets[id]!.name} up`} disabled={i === 0} onClick={() => move(i, i - 1)}><ArrowUp className="size-5" /></button>
              <button type="button" className={square} aria-label={`Move ${widgets[id]!.name} down`} disabled={i === draft.length - 1} onClick={() => move(i, i + 1)}><ArrowDown className="size-5" /></button>
              <button type="button" className={square} aria-label={`Remove ${widgets[id]!.name}`} onClick={() => setDraft(draft.filter((d) => d !== id))}><X className="size-5" /></button>
            </li>
          ))}
        </ol>
      </Card>
      {unused.length > 0 && (
        <Card title="Not shown">
          <ul className="divide-y divide-line">
            {unused.map((id) => (
              <li key={id} className="flex items-center justify-between gap-3 py-2">
                <span><span className="block font-medium">{widgets[id]!.name}</span><span className="text-sm text-soft">{widgets[id]!.about}</span></span>
                <Button className="!px-3" icon={<Plus className="size-4" />} aria-label={`Add ${widgets[id]!.name}`} onClick={() => setDraft([...draft, id])}>Add</Button>
              </li>
            ))}
          </ul>
        </Card>
      )}
      <ErrorNote>{error}</ErrorNote>
      <div className="flex gap-2">
        <Button kind="main" className="flex-1" busy={!!busy} onClick={save}>Save</Button>
        <Button className="flex-1" onClick={() => setDraft(null)}>Cancel</Button>
      </div>
    </div>
  )
}
