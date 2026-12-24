import { useState } from 'react'
import { api } from '../api'
import { queryClient, useAction } from '../data'
import { Button, Card, ErrorNote, Field } from '../ui'

export function SignIn() {
  const [name, setName] = useState('')
  const [password, setPassword] = useState('')
  const { busy, error, run } = useAction()
  const submit = () =>
    run('in', async () => {
      await api.post('/session', { name, password })
      await queryClient.resetQueries()
    })
  return (
    <main className="mx-auto max-w-sm p-4 pt-[12vh]">
      <img src="/icon.svg" alt="" className="mx-auto mb-4 size-14" />
      <h1 className="mb-6 text-center text-2xl font-semibold">Irrigation</h1>
      <Card>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); void submit() }}>
          <Field label="Name" value={name} onChange={(e) => setName(e.target.value)} autoComplete="username" autoCapitalize="none" autoFocus required />
          <Field label="Password" type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" required />
          <ErrorNote>{error}</ErrorNote>
          <Button type="submit" kind="main" busy={busy !== null} className="w-full">Sign in</Button>
        </form>
      </Card>
    </main>
  )
}
