import { CalendarClock, CircleUserRound, Droplets, Footprints, History as HistoryIcon, LayoutDashboard, LogOut, Settings as SettingsIcon } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Link, NavLink, Navigate, Route, Routes, useLocation } from 'react-router'
import { api, type User } from './api'
import { queryClient, useAction, useLiveFeed, useSession } from './data'
import { currentLook, setLook } from './look'
import { Connect } from './pages/Connect'
import { Dashboard } from './pages/Dashboard'
import { History } from './pages/History'
import { Programs } from './pages/Programs'
import { Reports } from './pages/Reports'
import { RunNow } from './pages/RunNow'
import { SettingsPage } from './pages/SettingsPage'
import { Setup } from './pages/Setup'
import { SignIn } from './pages/SignIn'
import { SoilPage } from './pages/SoilPage'
import { Walk } from './pages/Walk'
import { Choice, ErrorNote, Loading } from './ui'

export function App() {
  const session = useSession()
  // Setup goes on after the steps that the app can't do without, so it says itself when it is done.
  const [settingUp, setSettingUp] = useState(false)
  const needsSetup = !!(session.data?.needsFirstUser || session.data?.needsController)
  useEffect(() => { if (needsSetup) setSettingUp(true) }, [needsSetup])
  if (!session.data) return session.error ? <div className="mx-auto max-w-md p-6"><ErrorNote>{session.error.message}</ErrorNote></div> : <Loading />
  if (needsSetup || (settingUp && session.data.user)) return <Setup needsUser={session.data.needsFirstUser} onDone={() => setSettingUp(false)} />
  if (!session.data.user) return <SignIn />
  if (location.pathname === '/connect') return <Connect user={session.data.user} />
  return <Main user={session.data.user} />
}

const pages = [
  { to: '/', label: 'Dashboard', icon: LayoutDashboard, page: <Dashboard /> },
  { to: '/run', label: 'Run now', icon: Droplets, page: <RunNow /> },
  { to: '/walk', label: 'Walk', icon: Footprints, page: <Walk /> },
  { to: '/programs', label: 'Programs', icon: CalendarClock, page: <Programs /> },
  { to: '/history', label: 'History', icon: HistoryIcon, page: <History /> },
]

function Main({ user }: { user: User }) {
  useLiveFeed()
  const { pathname } = useLocation()
  useEffect(() => { scrollTo(0, 0) }, [pathname])
  return (
    <div className="mx-auto max-w-5xl pb-24 sm:pb-10">
      <header className="flex items-center justify-between px-4 pt-3">
        <Link to="/" className="flex min-h-11 items-center gap-2 text-lg font-semibold">
          <img src="/icon.svg" alt="" className="size-8" /> Irrigation
        </Link>
        <AccountMenu user={user} />
      </header>
      <nav
        aria-label="Main"
        className="fixed inset-x-0 bottom-0 z-10 border-t border-line bg-card pb-[env(safe-area-inset-bottom)] sm:static sm:mx-4 sm:mt-3 sm:rounded-2xl sm:border sm:pb-0"
      >
        <ul className="mx-auto flex max-w-2xl">
          {pages.map(({ to, label, icon: Icon }) => (
            <li key={to} className="flex-1">
              <NavLink
                to={to}
                className="flex min-h-14 flex-col items-center justify-center gap-0.5 text-xs text-soft aria-[current=page]:font-semibold aria-[current=page]:text-accent sm:min-h-12 sm:flex-row sm:gap-2 sm:text-sm"
              >
                <Icon className="size-5" aria-hidden />
                {label}
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
      <main className={`mx-auto space-y-4 p-4 ${pathname === '/' ? '' : 'max-w-2xl'}`}>
        <Routes>
          {pages.map(({ to, page }) => <Route key={to} path={to} element={page} />)}
          <Route path="/reports" element={<Reports />} />
          <Route path="/soil" element={<SoilPage />} />
          <Route path="/settings" element={<SettingsPage />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </main>
    </div>
  )
}

function AccountMenu({ user }: { user: User }) {
  const [open, setOpen] = useState(false)
  const [look, pickLook] = useState(currentLook)
  const menu = useRef<HTMLDivElement>(null)
  const { busy, error, run } = useAction()
  useEffect(() => {
    if (!open) return
    const close = (e: Event) => {
      if (e instanceof KeyboardEvent ? e.key === 'Escape' : !menu.current?.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('pointerdown', close)
    document.addEventListener('keydown', close)
    return () => {
      document.removeEventListener('pointerdown', close)
      document.removeEventListener('keydown', close)
    }
  }, [open])
  const item = 'flex min-h-12 w-full items-center gap-3 px-4 text-left hover:bg-tint'
  const signOut = () => run('out', async () => { await api.delete('/session'); await queryClient.resetQueries() })
  return (
    <div ref={menu} className="relative">
      <button type="button" aria-expanded={open} aria-label="Account and settings" onClick={() => setOpen(!open)} className="flex min-h-11 max-w-48 items-center gap-2 rounded-xl px-2 text-soft hover:text-ink">
        <span className="truncate text-sm">{user.name}</span>
        <CircleUserRound className="size-6 shrink-0" aria-hidden />
      </button>
      {open && (
        <div className="absolute right-0 z-20 mt-1 w-72 overflow-hidden rounded-2xl border border-line bg-card shadow-lg">
          <div className="border-b border-line px-4 py-3">
            <p className="truncate font-medium">{user.name}</p>
            <p className="truncate text-sm text-soft">{user.email}</p>
          </div>
          <div className="border-b border-line p-3">
            <Choice label="Look on this device" value={look} onPick={(next) => { setLook(next); pickLook(next) }}
              options={[{ value: 'auto', label: 'Auto' }, { value: 'light', label: 'Light' }, { value: 'dark', label: 'Dark' }]} />
          </div>
          <Link to="/settings" className={item} onClick={() => setOpen(false)}><SettingsIcon className="size-5 text-soft" aria-hidden /> Settings</Link>
          <button type="button" disabled={!!busy} className={item} onClick={signOut}><LogOut className="size-5 text-soft" aria-hidden /> Sign out</button>
          {error && <div className="p-3"><ErrorNote>{error}</ErrorNote></div>}
        </div>
      )}
    </div>
  )
}
