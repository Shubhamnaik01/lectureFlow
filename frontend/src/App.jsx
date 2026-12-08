import { Link, Navigate, Route, Routes } from 'react-router-dom'
import { useAuth } from './AuthContext'
import { homeFor } from './components/Shell'
import Shell from './components/Shell'
import Login from './Login'
import ChangePassword from './ChangePassword'
import Account from './pages/Account'
import AdminOverview from './pages/AdminOverview'
import AdminDirectory from './pages/AdminDirectory'
import AdminLectures from './pages/AdminLectures'
import TimetablePage from './pages/TimetablePage'
import ProfessorOverview from './pages/ProfessorOverview'
import Subjects from './pages/Subjects'
import StudentOverview from './pages/StudentOverview'
import { Button, Notice } from './components/UI'

function Guard({ role, children }) {
  const { user } = useAuth()
  if (!user) return <Navigate to="/login" replace />
  if (user.mustChangePassword) return <Navigate to="/change-password" replace />
  if (role && !user.roles.includes(role)) return <Navigate to="/unauthorized" replace />
  return children
}

function MessagePage({ title, children }) {
  return <div className="message-page"><div className="message-card"><span className="brand-mark">LF</span><h1>{title}</h1><p>{children}</p><Link className="button button-primary" to="/">Return to LectureFlow</Link></div></div>
}

export default function App() {
  const { user, state, refresh } = useAuth()
  if (state === 'loading') return <MessagePage title="Opening LectureFlow">Checking your session…</MessagePage>
  if (state === 'error') return <div className="message-page"><div className="message-card"><h1>Connection unavailable</h1><Notice>LectureFlow could not check your session.</Notice><Button onClick={refresh}>Try again</Button></div></div>
  return <Routes>
    <Route path="/login" element={user ? <Navigate to={homeFor(user)} replace /> : <Login />} />
    <Route path="/change-password" element={!user ? <Navigate to="/login" replace /> : <ChangePassword />} />
    <Route path="/" element={<Navigate to={user ? homeFor(user) : '/login'} replace />} />
    <Route path="/unauthorized" element={<MessagePage title="Access restricted">Your account does not have access to that page.</MessagePage>} />
    <Route element={<Guard><Shell /></Guard>}>
      <Route path="/account" element={<Account />} />
      <Route path="/admin" element={<Guard role="Admin"><AdminOverview /></Guard>} />
      <Route path="/admin/professors" element={<Guard role="Admin"><AdminDirectory type="professors" /></Guard>} />
      <Route path="/admin/students" element={<Guard role="Admin"><AdminDirectory type="students" /></Guard>} />
      <Route path="/admin/batches" element={<Guard role="Admin"><AdminDirectory type="batches" /></Guard>} />
      <Route path="/admin/lectures" element={<Guard role="Admin"><AdminLectures /></Guard>} />
      <Route path="/admin/timetable" element={<Guard role="Admin"><TimetablePage role="Admin" /></Guard>} />
      <Route path="/professor" element={<Guard role="Professor"><ProfessorOverview /></Guard>} />
      <Route path="/professor/subjects" element={<Guard role="Professor"><Subjects /></Guard>} />
      <Route path="/professor/timetable" element={<Guard role="Professor"><TimetablePage role="Professor" /></Guard>} />
      <Route path="/student" element={<Guard role="Student"><StudentOverview /></Guard>} />
      <Route path="/student/timetable" element={<Guard role="Student"><TimetablePage role="Student" /></Guard>} />
    </Route>
    <Route path="*" element={<MessagePage title="Page not found">The page you requested does not exist.</MessagePage>} />
  </Routes>
}
