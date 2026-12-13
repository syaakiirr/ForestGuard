import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, setUnauthorizedHandler, tokenStore, type Role, type User } from './api'

interface AuthState {
  user: User | null
  loading: boolean
  login: (email: string, password: string) => Promise<void>
  register: (body: unknown) => Promise<void>
  logout: () => void
  has: (...roles: Role[]) => boolean
  isStaff: boolean
}

const Ctx = createContext<AuthState | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(null)
  const [loading, setLoading] = useState(true)

  const logout = useCallback(() => {
    tokenStore.clear()
    setUser(null)
  }, [])

  useEffect(() => {
    setUnauthorizedHandler(logout)
    if (!tokenStore.get()) { setLoading(false); return }
    api.get<User>('/api/auth/me').then(setUser).catch(logout).finally(() => setLoading(false))
  }, [logout])

  const value = useMemo<AuthState>(() => {
    const has = (...roles: Role[]) => !!user && roles.some((r) => user.roles.includes(r))
    return {
      user, loading, logout, has,
      isStaff: has('Officer', 'Supervisor', 'Admin'),
      login: async (email, password) => {
        const r = await api.post<{ token: string; user: User }>('/api/auth/login', { email, password })
        tokenStore.set(r.token)
        setUser(r.user)
      },
      register: async (body) => {
        const r = await api.post<{ token: string; user: User }>('/api/auth/register', body)
        tokenStore.set(r.token)
        setUser(r.user)
      },
    }
  }, [user, loading, logout])

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>
}

export function useAuth() {
  const c = useContext(Ctx)
  if (!c) throw new Error('useAuth outside AuthProvider')
  return c
}
