import { Field } from '../ui'

export interface Account {
  email: string
  name: string
}

export function AccountFields({ value, onChange, own = true }: { value: Account; onChange: (change: Partial<Account>) => void; own?: boolean }) {
  return (
    <>
      <Field label="Email" hint={own ? 'You sign in with this.' : 'They sign in with this.'} type="email" value={value.email} onChange={(e) => onChange({ email: e.target.value })} autoComplete={own ? 'username' : 'off'} required />
      <Field label={own ? 'Your name' : 'Their name'} hint="Shown beside runs that this person starts." maxLength={40} value={value.name} onChange={(e) => onChange({ name: e.target.value })} autoComplete={own ? 'name' : 'off'} required />
    </>
  )
}

export const PasswordField = ({ label = 'Password', value, onChange }: { label?: string; value: string; onChange: (value: string) => void }) => (
  <Field label={label} hint="At least 10 characters." type="password" minLength={10} value={value} onChange={(e) => onChange(e.target.value)} autoComplete="new-password" required />
)
