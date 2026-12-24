import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, type User } from '../api'
import { useAction } from '../data'
import { Button, Card, ErrorNote, Loading } from '../ui'
import { Powers } from './Powers'

/** Asks whether an assistant may have an access key. The assistant sent the user here. */
export function Connect({ user }: { user: User }) {
  const [asked] = useState(() => new URLSearchParams(location.search))
  const clientId = asked.get('client_id') ?? ''
  const redirectUri = asked.get('redirect_uri') ?? ''
  const app = useQuery({
    queryKey: ['connect', clientId, redirectUri],
    queryFn: () => api.get<{ name: string; host: string; onThisComputer: boolean }>(`/connect?${new URLSearchParams({ clientId, redirectUri })}`),
    retry: false,
  })
  const [powers, setPowers] = useState({ mayWater: true, mayChange: true })
  const { busy, error, run } = useAction()
  const valid = asked.get('response_type') === 'code' && asked.get('code_challenge_method') === 'S256'
  const agree = () =>
    run('yes', async () => {
      const { goTo } = await api.post<{ goTo: string }>('/connect', { clientId, redirectUri, codeChallenge: asked.get('code_challenge'), state: asked.get('state'), ...powers })
      location.assign(goTo)
    })
  const problem = app.error?.message ?? (valid ? null : "This request to connect isn't valid. Start again from the assistant.")
  return (
    <main className="mx-auto max-w-md space-y-4 p-4 pt-[8vh]">
      <img src="/icon.svg" alt="" className="mx-auto size-14" />
      {problem ? <ErrorNote>{problem}</ErrorNote> : !app.data ? <Loading /> : (
        <Card>
          <h1 className="mb-3 text-xl font-semibold break-words">Let {app.data.name} into your garden?</h1>
          <p className="mb-4 text-soft">
            It will act as {user.name}, through {app.data.onThisComputer ? 'a program on this computer' : <strong className="break-all text-ink">{app.data.host}</strong>}. Go on only if you asked for this yourself just now.
          </p>
          <Powers value={powers} onChange={setPowers} />
          <p className="my-4 text-sm text-soft">You can end this at any time in Settings, under Assistants and shortcuts.</p>
          <ErrorNote>{error}</ErrorNote>
          <div className="flex gap-3">
            <Button kind="main" className="flex-1" busy={busy !== null} onClick={agree}>Let it in</Button>
            <Button className="flex-1" onClick={() => location.assign('/')}>No</Button>
          </div>
        </Card>
      )}
    </main>
  )
}
