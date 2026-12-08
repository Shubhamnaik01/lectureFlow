import { useEffect, useState } from 'react'
import { Link, Navigate, NavLink, Route, Routes, useParams } from 'react-router-dom'
import { BookOpen, Building2, GraduationCap, LayoutGrid, LogOut, ShieldCheck } from 'lucide-react'
import { useAuth } from './AuthContext'
import { api } from './api'
import ChangePassword from './ChangePassword'
import Login from './Login'

const roles = ['Admin', 'Professor', 'Student']
const roleIcons = { Admin: ShieldCheck, Professor: BookOpen, Student: GraduationCap }
const home = user => {
  if (user.mustChangePassword) return '/change-password'
  const role = roles.find(role => user.roles.includes(role))
  return role ? '/workspace/' + role.toLowerCase() : '/unauthorized'
}

function Notice({ title, children }) {
  return <main className="notice"><h1>{title}</h1>{children}</main>
}

function Workspace({ role }) {
  const { user, refresh } = useAuth()
  const [state, setState] = useState('loading')
  const [attempt, retry] = useState(0)
  useEffect(() => {
    let active = true
    setState('loading')
    api('workspaces/' + role.toLowerCase()).then(() => {
      if (active) setState('ready')
    }).catch(error => {
      if (!active) return
      if (error.status === 401 || error.status === 403) void refresh()
      else setState('error')
    })
    return () => { active = false }
  }, [role, attempt])

  if (state === 'loading') return <Notice title="Opening workspace…" />
  if (state === 'error') return <Notice title="Workspace unavailable"><button onClick={() => retry(attempt + 1)}>Try again</button></Notice>
  const Icon = roleIcons[role]
  return <main className="workspace">
    <nav aria-label="Workspaces">{roles.filter(item => user.roles.includes(item)).map(item =>
      <NavLink key={item} to={'/workspace/' + item.toLowerCase()}><LayoutGrid size={16} />{item} workspace</NavLink>)}</nav>
    <h1>{role} workspace</h1>
    <section className="profile">
      <div className="key-tile"><Icon size={24} /></div>
      <div><h2>{user.name}</h2><p>{user.email}</p></div>
    </section>
  </main>
}

function ProtectedWorkspace() {
  const { slug } = useParams()
  const { user } = useAuth()
  if (!user) return <Navigate replace to="/login" />
  if (user.mustChangePassword) return <Navigate replace to="/change-password" />
  const role = roles.find(item => item.toLowerCase() === slug)
  if (!role || !user.roles.includes(role)) return <Navigate replace to="/unauthorized" />
  return <Workspace key={role} role={role} />
}

export default function App() {
  const { user, state, refresh, logout } = useAuth()
  const [signingOut, setSigningOut] = useState(false)
  const [error, setError] = useState('')
  async function signOut() {
    setSigningOut(true)
    setError('')
    try { await logout() }
    catch { setError('Sign out failed. Please try again.') }
    finally { setSigningOut(false) }
  }
  return <div className="min-h-screen flex flex-col">
    <header className="masthead">
      <Link className="brand" to="/"><span className="brand-mark"><BookOpen size={21} strokeWidth={2.15} /></span>LectureFlow</Link>
      {user ? <button className="signout" disabled={signingOut} onClick={signOut}><LogOut size={16} />Sign out</button>
        : <span className="portal"><Building2 size={16} /> Institute portal</span>}
    </header>
    {error && <p role="alert" className="error text-center">{error}</p>}
    {state === 'loading' ? <Notice title="Checking your session…" /> :
      state === 'error' ? <Notice title="Unable to connect"><p>Check your connection to the institute portal.</p><button onClick={refresh}>Try again</button></Notice> :
      <Routes>
        <Route path="/login" element={user ? <Navigate replace to={home(user)} /> : <Login />} />
        <Route path="/change-password" element={!user ? <Navigate replace to="/login" /> : <ChangePassword />} />
        <Route path="/workspace/:slug" element={<ProtectedWorkspace />} />
        <Route path="/unauthorized" element={!user ? <Navigate replace to="/login" /> :
          <Notice title="Access restricted"><p>Your account does not have access to this workspace.</p>{home(user) !== '/unauthorized' && <Link to={home(user)}>Return to my workspace</Link>}</Notice>} />
        <Route path="/" element={<Navigate replace to={user ? home(user) : '/login'} />} />
        <Route path="*" element={<Notice title="Page unavailable"><Link to="/">Return to the portal</Link></Notice>} />
      </Routes>}
  </div>
}
