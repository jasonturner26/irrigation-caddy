import { CalendarClock, Droplets, Footprints, History as HistoryIcon, Settings as SettingsIcon } from 'lucide-react'
import { useEffect } from 'react'
import { NavLink, Navigate, Route, Routes, useLocation } from 'react-router'
import { useLiveFeed, useSession } from './data'
import { History } from './pages/History'
import { Home } from './pages/Home'
import { Programs } from './pages/Programs'
import { SettingsPage } from './pages/SettingsPage'
import { Setup } from './pages/Setup'
import { SignIn } from './pages/SignIn'
import { Walk } from './pages/Walk'
import { ErrorNote, Loading } from './ui'

export function App() {
  const session = useSession()
  if (!session.data) return session.error ? <Centered><ErrorNote>{session.error.message}</ErrorNote></Centered> : <Loading />
  if (session.data.needsFirstUser || session.data.needsController) return <Setup needsUser={session.data.needsFirstUser} />
  if (!session.data.user) return <SignIn />
  return <Main />
}

const Centered = ({ children }: { children: React.ReactNode }) => <div className="mx-auto max-w-md p-6">{children}</div>

const pages = [
  { to: '/', label: 'Zones', icon: Droplets, page: <Home /> },
  { to: '/walk', label: 'Walk', icon: Footprints, page: <Walk /> },
  { to: '/programs', label: 'Programs', icon: CalendarClock, page: <Programs /> },
  { to: '/history', label: 'History', icon: HistoryIcon, page: <History /> },
  { to: '/settings', label: 'Settings', icon: SettingsIcon, page: <SettingsPage /> },
]

function Main() {
  useLiveFeed()
  const { pathname } = useLocation()
  useEffect(() => { scrollTo(0, 0) }, [pathname])
  return (
    <div className="mx-auto max-w-2xl pb-24 sm:pb-10">
      <nav
        aria-label="Main"
        className="fixed inset-x-0 bottom-0 z-10 border-t border-line bg-card pb-[env(safe-area-inset-bottom)] sm:static sm:mt-4 sm:mx-4 sm:rounded-2xl sm:border sm:pb-0"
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
      <main className="space-y-4 p-4">
        <Routes>
          {pages.map(({ to, page }) => <Route key={to} path={to} element={page} />)}
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </main>
    </div>
  )
}
