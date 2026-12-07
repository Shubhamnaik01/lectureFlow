import { createContext, useContext, useEffect, useState } from 'react'
import { api, post } from './api'

const AuthContext = createContext(null)
export const useAuth = () => useContext(AuthContext)

export function AuthProvider({ children }) {
  const [user, setUser] = useState(null)
  const [state, setState] = useState('loading')

  async function refresh() {
    setState('loading')
    try {
      setUser(await api('auth/me'))
      setState('ready')
    } catch (error) {
      setUser(null)
      setState(error.status === 401 ? 'ready' : 'error')
    }
  }

  useEffect(() => { void refresh() }, [])

  async function login(email, password) {
    setUser(await post('auth/login', { email, password }))
  }

  async function logout() {
    try { await post('auth/logout') }
    catch (error) { if (error.status !== 401) throw error }
    setUser(null)
  }

  return <AuthContext.Provider value={{ user, state, refresh, login, logout }}>{children}</AuthContext.Provider>
}
