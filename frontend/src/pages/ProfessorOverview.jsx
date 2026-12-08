import { Link } from 'react-router-dom'
import { BookOpen, CalendarDays, Clock3, Layers } from 'lucide-react'
import { useAuth } from '../AuthContext'
import { useData } from '../useData'
import { durationLabel, minutesBetween, dayName, lectureOrder, shortTime } from '../format'
import { DataState, PageHeader } from '../components/UI'

export default function ProfessorOverview() {
  const { user } = useAuth()
  const subjects = useData('professor/subjects')
  const timetable = useData('professor/timetable')
  const entries = timetable.data || []
  const totalMinutes = entries.reduce((sum, item) => sum + minutesBetween(item.startTime, item.endTime), 0)
  const stats = [
    ['Owned subjects', subjects.data?.length || 0, BookOpen, '/professor/subjects'],
    ['Weekly lectures', entries.length, CalendarDays, '/professor/timetable'],
    ['Assigned batches', new Set(entries.map(item => item.batchId)).size, Layers, '/professor/timetable'],
    ['Weekly teaching', durationLabel(totalMinutes), Clock3, '/professor/timetable'],
  ]
  const preview = [...entries].sort(lectureOrder).slice(0, 6)
  return <>
    <PageHeader eyebrow="PROFESSOR" title={`Welcome, ${user.name}`} description="Your subjects and recurring weekly teaching schedule." />
    <DataState loading={subjects.loading || timetable.loading} error={subjects.error || timetable.error} onRetry={() => { subjects.reload(); timetable.reload() }}>
      <div className="stat-grid">{stats.map(([label, value, Icon, path]) => <Link className="stat-card" to={path} key={label}><div className="stat-icon"><Icon size={19} /></div><p>{label}</p><strong>{value}</strong></Link>)}</div>
      <div className="overview-grid">
        <section className="panel"><div className="section-heading"><h2>Weekly lectures</h2><Link to="/professor/timetable">View timetable</Link></div>
          {preview.length ? <div className="compact-list">{preview.map(item => <div key={item.id}><span className="time-chip">{dayName(item.dayOfWeek).slice(0, 3)} · {shortTime(item.startTime)}</span><div><strong>{item.subjectName}</strong><small>{item.batchName} · {shortTime(item.startTime)}–{shortTime(item.endTime)}</small></div></div>)}</div> : <p className="muted">No lectures scheduled yet.</p>}
        </section>
        <section className="panel"><div className="section-heading"><h2>My subjects</h2><Link to="/professor/subjects">Manage subjects</Link></div>
          {subjects.data?.length ? <ul className="simple-list">{subjects.data.slice(0, 6).map(item => <li key={item.id}>{item.name}</li>)}</ul> : <p className="muted">You have not defined a subject yet.</p>}
        </section>
      </div>
    </DataState>
  </>
}
