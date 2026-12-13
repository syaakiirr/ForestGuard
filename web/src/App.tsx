import { useState, type ReactNode } from 'react'
import { BrowserRouter, Navigate, NavLink, Route, Routes, useLocation } from 'react-router-dom'
import { AuthProvider, useAuth } from './auth'
import type { Role } from './api'
import { LoginPage, RegisterPage } from './pages/Auth'
import { ApplicationsPage, ApplicationDetailPage, ApplicationEditPage } from './pages/Applications'
import { PermitsPage, PermitDetailPage, LegacyPermitPage } from './pages/Permits'
import { CompanyPage, CompaniesPage, UsersPage, AuditPage, DatasetsPage } from './pages/Admin'
import { OverviewPage, AlertsPage, AlertDetailPage, InvestigationsPage, InvestigationDetailPage } from './pages/Enforcement'
import { MonitoringPage, JobDetailPage } from './pages/Monitoring'

interface NavItem { to: string; label: string; roles?: Role[] }
const STAFF: Role[] = ['Officer', 'Supervisor', 'Admin']
const COMPANY: Role[] = ['Applicant', 'TeamLeader']

const NAV: { group: string; items: NavItem[] }[] = [
  { group: 'Penguatkuasaan', items: [
    { to: '/', label: 'Ringkasan', roles: STAFF },
    { to: '/alerts', label: 'Amaran', roles: STAFF },
    { to: '/investigations', label: 'Siasatan', roles: STAFF },
  ] },
  { group: 'Permit', items: [
    { to: '/applications', label: 'Permohonan' },
    { to: '/permits', label: 'Permit' },
    { to: '/company', label: 'Syarikat saya', roles: COMPANY },
  ] },
  { group: 'Pemantauan', items: [
    { to: '/monitoring', label: 'Imej satelit & job', roles: STAFF },
    { to: '/datasets', label: 'Lapisan rujukan', roles: STAFF },
  ] },
  { group: 'Pentadbiran', items: [
    { to: '/companies', label: 'Syarikat', roles: STAFF },
    { to: '/users', label: 'Pengguna', roles: ['Admin'] },
    { to: '/audit', label: 'Jejak audit', roles: ['Supervisor', 'Admin'] },
  ] },
]

function Shell({ children }: { children: ReactNode }) {
  const { user, has, logout } = useAuth()
  const [open, setOpen] = useState(false)
  const loc = useLocation()
  const groups = NAV.map((g) => ({ ...g, items: g.items.filter((i) => !i.roles || has(...i.roles)) })).filter((g) => g.items.length)

  const nav = (
    <nav aria-label="Navigasi utama" className="flex flex-col gap-5 p-4">
      {groups.map((g) => (
        <div key={g.group}>
          <p className="mb-1 px-2 text-xs font-medium text-[#c9d6cf]">{g.group}</p>
          <ul>
            {g.items.map((i) => (
              <li key={i.to}>
                <NavLink to={i.to} end={i.to === '/'} onClick={() => setOpen(false)}
                  className={({ isActive }) => `flex min-h-11 items-center rounded px-2 text-sm ${isActive ? 'bg-white/12 font-medium text-white' : 'text-[#e4ebe7] hover:bg-white/8'}`}>
                  {i.label}
                </NavLink>
              </li>
            ))}
          </ul>
        </div>
      ))}
    </nav>
  )

  return (
    <div className="flex min-h-full flex-col md:flex-row">
      <a href="#main" className="sr-only focus:not-sr-only focus:absolute focus:z-[2000] focus:m-2 focus:rounded focus:bg-panel focus:px-3 focus:py-2">Langkau ke kandungan</a>
      <header className="flex items-center justify-between bg-forest px-4 py-2 text-white md:hidden">
        <span className="font-semibold">ForestGuard</span>
        <button onClick={() => setOpen((v) => !v)} aria-expanded={open} aria-controls="mobile-nav" className="min-h-11 rounded px-3 text-sm hover:bg-white/10">
          {open ? 'Tutup menu' : 'Menu'}
        </button>
      </header>
      {open && <div id="mobile-nav" className="bg-forest md:hidden">{nav}</div>}

      <aside className="hidden w-60 shrink-0 flex-col bg-forest text-white md:flex">
        <div className="border-b border-white/15 px-6 py-5">
          <p className="text-lg font-semibold tracking-tight">ForestGuard</p>
          <p className="text-xs text-[#c9d6cf]">Pemantauan pembalakan · Pahang</p>
        </div>
        <div className="flex-1 overflow-y-auto">{nav}</div>
        <div className="border-t border-white/15 p-4 text-sm">
          <p className="truncate font-medium">{user?.fullName}</p>
          <p className="truncate text-xs text-[#c9d6cf]">{user?.companyName ?? user?.roles.join(', ')}</p>
          <button onClick={logout} className="mt-2 min-h-11 text-sm text-white underline underline-offset-2 hover:no-underline">Log keluar</button>
        </div>
      </aside>

      <main id="main" key={loc.pathname} className="min-w-0 flex-1 px-4 py-5 md:px-8 md:py-7">
        {children}
        <div className="mt-8 md:hidden"><button onClick={logout} className="min-h-11 text-sm text-forest underline">Log keluar ({user?.email})</button></div>
      </main>
    </div>
  )
}

function Guard({ roles, children }: { roles?: Role[]; children: ReactNode }) {
  const { user, loading, has } = useAuth()
  if (loading) return <p className="p-8 text-sm text-ink-soft" role="status">Memuatkan…</p>
  if (!user) return <Navigate to="/login" replace />
  if (roles && !has(...roles)) return <Shell><p className="text-sm">Halaman ini hanya untuk peranan: {roles.join(', ')}.</p></Shell>
  return <Shell>{children}</Shell>
}

function Home() {
  const { isStaff, user, loading } = useAuth()
  if (loading) return null
  if (!user) return <Navigate to="/login" replace />
  return isStaff ? <Guard><OverviewPage /></Guard> : <Navigate to="/applications" replace />
}

export default function App() {
  return (
    <AuthProvider>
      <BrowserRouter>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/register" element={<RegisterPage />} />
          <Route path="/" element={<Home />} />
          <Route path="/alerts" element={<Guard roles={STAFF}><AlertsPage /></Guard>} />
          <Route path="/alerts/:id" element={<Guard roles={STAFF}><AlertDetailPage /></Guard>} />
          <Route path="/investigations" element={<Guard roles={STAFF}><InvestigationsPage /></Guard>} />
          <Route path="/investigations/:id" element={<Guard roles={STAFF}><InvestigationDetailPage /></Guard>} />
          <Route path="/applications" element={<Guard><ApplicationsPage /></Guard>} />
          <Route path="/applications/new" element={<Guard roles={COMPANY}><ApplicationEditPage /></Guard>} />
          <Route path="/applications/:id" element={<Guard><ApplicationDetailPage /></Guard>} />
          <Route path="/applications/:id/edit" element={<Guard roles={COMPANY}><ApplicationEditPage /></Guard>} />
          <Route path="/permits" element={<Guard><PermitsPage /></Guard>} />
          <Route path="/permits/legacy" element={<Guard roles={STAFF}><LegacyPermitPage /></Guard>} />
          <Route path="/permits/:id" element={<Guard><PermitDetailPage /></Guard>} />
          <Route path="/company" element={<Guard roles={COMPANY}><CompanyPage /></Guard>} />
          <Route path="/monitoring" element={<Guard roles={STAFF}><MonitoringPage /></Guard>} />
          <Route path="/monitoring/jobs/:id" element={<Guard roles={STAFF}><JobDetailPage /></Guard>} />
          <Route path="/datasets" element={<Guard roles={STAFF}><DatasetsPage /></Guard>} />
          <Route path="/companies" element={<Guard roles={STAFF}><CompaniesPage /></Guard>} />
          <Route path="/users" element={<Guard roles={['Admin']}><UsersPage /></Guard>} />
          <Route path="/audit" element={<Guard roles={['Supervisor', 'Admin']}><AuditPage /></Guard>} />
          <Route path="*" element={<Guard><p className="text-sm">Halaman tidak dijumpai.</p></Guard>} />
        </Routes>
      </BrowserRouter>
    </AuthProvider>
  )
}
