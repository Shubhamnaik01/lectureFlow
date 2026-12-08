import { Link } from 'react-router-dom'
import { BookOpen, CalendarDays, Layers } from 'lucide-react'
import { useAuth } from '../AuthContext'
import { useData } from '../useData'
import { dayName, lectureOrder, shortTime } from '../format'
import { DataState, PageHeader } from '../components/UI'

export default function StudentOverview() {
  const { user } = useAuth()
  const profile = useData('student/profile')
  const timetable = useData('student/timetable')
  const entries = timetable.data || []
  const subjects = new Set(entries.map(item => item.subjectId)).size
  return <><PageHeader eyebrow="STUDENT" title={`Welcome, ${user.name}`} description="Your timetable follows your assigned batch automatically." />
    <DataState loading={profile.loading || timetable.loading} error={profile.error || timetable.error} onRetry={() => { profile.reload(); timetable.reload() }}><div className="stat-grid"><div className="stat-card"><div className="stat-icon"><Layers size={19} /></div><p>Assigned batch</p><strong className="stat-text">{profile.data?.batchName}</strong><small>{profile.data?.batchIsActive ? 'Active' : 'Inactive'} batch</small></div><Link className="stat-card" to="/student/timetable"><div className="stat-icon"><CalendarDays size={19} /></div><p>Weekly lectures</p><strong>{entries.length}</strong></Link><Link className="stat-card" to="/student/timetable"><div className="stat-icon"><BookOpen size={19} /></div><p>Scheduled subjects</p><strong>{subjects}</strong></Link></div><section className="panel"><div className="section-heading"><h2>Weekly schedule</h2><Link to="/student/timetable">View full timetable</Link></div>{entries.length ? <div className="compact-list">{[...entries].sort(lectureOrder).slice(0, 8).map(item => <div key={item.id}><span className="time-chip">{dayName(item.dayOfWeek).slice(0, 3)} · {shortTime(item.startTime)}</span><div><strong>{item.subjectName}</strong><small>{item.professorName} · {shortTime(item.startTime)}–{shortTime(item.endTime)}</small></div></div>)}</div> : <p className="muted">No lectures are scheduled for your batch yet.</p>}</section></DataState>
  </>
}
