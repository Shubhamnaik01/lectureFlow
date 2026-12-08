import { useState } from 'react'
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { BookOpen, CalendarDays, GraduationCap, LayoutDashboard, Layers, LogOut, Menu, Settings, Users, UserRound, X } from 'lucide-react'
import { useAuth } from '../AuthContext'
import { Notice } from './UI'

const menu = {
  Admin: [
    ['/admin', 'Overview', LayoutDashboard], ['/admin/professors', 'Professors', UserRound],
    ['/admin/students', 'Students', Users], ['/admin/batches', 'Batches', Layers],
    ['/admin/lectures', 'Lectures', BookOpen], ['/admin/timetable', 'Timetable', CalendarDays],
  ],
  Professor: [
    ['/professor', 'Overview', LayoutDashboard], ['/professor/subjects', 'My subjects', BookOpen],
    ['/professor/timetable', 'My timetable', CalendarDays],
  ],
  Student: [['/student', 'Overview', LayoutDashboard], ['/student/timetable', 'My timetable', CalendarDays]],
}

export const homeFor = user => user?.mustChangePassword ? '/change-password' :
  user?.roles?.includes('Admin') ? '/admin' : user?.roles?.includes('Professor') ? '/professor' :
    user?.roles?.includes('Student') ? '/student' : '/unauthorized'

export default function Shell() {
  const { user, logout } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const role = ['Admin', 'Professor', 'Student'].find(item => user.roles.includes(item))
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function signOut() {
    if (busy) return
    setBusy(true); setError('')
    try { await logout(); navigate('/login', { replace: true }) }
    catch (failure) { setError(failure.message) }
    finally { setBusy(false) }
  }
  const current = [...(menu[role] || []), ['/account', 'Account settings']].find(([path]) => path === location.pathname)
  return <div className="app-frame">
    {open && <button className="drawer-scrim" aria-label="Close navigation" onClick={() => setOpen(false)} />}
    <aside className={`sidebar ${open ? 'sidebar-open' : ''}`}>
      <div className="sidebar-top"><NavLink to={homeFor(user)} className="sidebar-brand" onClick={() => setOpen(false)}><span className="brand-mark"><BookOpen size={21} /></span><span>LectureFlow</span></NavLink><button className="mobile-close" aria-label="Close navigation" onClick={() => setOpen(false)}><X /></button></div>
      <div className="institute-label">INSTITUTE PORTAL <span>{role}</span></div>
      <nav aria-label="Main navigation" className="sidebar-nav">{(menu[role] || []).map(([path, label, Icon]) =>
        <NavLink key={path} end to={path} onClick={() => setOpen(false)}><Icon size={18} /><span>{label}</span></NavLink>)}</nav>
      <div className="sidebar-bottom"><NavLink to="/account" onClick={() => setOpen(false)}><Settings size={18} />Account settings</NavLink><button type="button" onClick={signOut} disabled={busy}><LogOut size={18} />{busy ? 'Signing out…' : 'Sign out'}</button></div>
    </aside>
    <div className="app-main"><header className="topbar"><button className="menu-toggle" aria-label="Open navigation" onClick={() => setOpen(true)}><Menu size={22} /></button><span className="topbar-title">{current?.[1] || 'LectureFlow'}</span><div className="user-chip"><span className="user-avatar">{user.name?.charAt(0)?.toUpperCase()}</span><span><strong>{user.name}</strong><small>{role}</small></span></div></header><main className="content"><Notice>{error}</Notice><Outlet /></main></div>
  </div>
}
