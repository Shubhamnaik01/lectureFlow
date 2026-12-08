import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { ArrowRight, BookOpen, CalendarDays, GraduationCap, Layers, UserRound } from 'lucide-react'
import { api } from '../api'
import { DataState, PageHeader } from '../components/UI'
import { dayName, lectureOrder, shortTime } from '../format'

export default function AdminOverview() {
  const [data, setData] = useState(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(true)
  const [revision, setRevision] = useState(0)
  useEffect(() => {
    let active = true
    setLoading(true); setError('')
    Promise.all(['admin/professors', 'admin/students', 'admin/batches', 'admin/timetable'].map(path => api(path)))
      .then(([professors, students, batches, timetable]) => { if (active) setData({ professors, students, batches, timetable }) })
      .catch(failure => { if (active) setError(failure.message) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [revision])
  const stats = data && [
    ['Professors', data.professors.length, 'Total accounts', UserRound, '/admin/professors'],
    ['Students', data.students.length, 'Total accounts', GraduationCap, '/admin/students'],
    ['Active batches', data.batches.filter(item => item.isActive).length, 'Currently available', Layers, '/admin/batches'],
    ['Weekly lectures', data.timetable.length, 'Scheduled and active', BookOpen, '/admin/lectures'],
  ]
  return <><PageHeader eyebrow="ADMINISTRATION" title="Overview" description="Manage people, batches and the recurring lecture schedule." />
    <DataState loading={loading} error={error} onRetry={() => setRevision(value => value + 1)}>
      {data && <><div className="stat-grid">{stats.map(([label, value, detail, Icon, path]) => <Link to={path} className="stat-card" key={label}><div className="stat-icon"><Icon size={19} /></div><p>{label}</p><strong>{value}</strong><small>{detail}</small></Link>)}</div>
        <div className="overview-grid"><section className="panel"><div className="section-heading"><h2>Weekly schedule</h2><Link to="/admin/timetable">View timetable <ArrowRight size={16} /></Link></div>{data.timetable.length ? <div className="compact-list">{[...data.timetable].sort(lectureOrder).slice(0, 6).map(item => <div key={item.id}><span className="time-chip">{dayName(item.dayOfWeek).slice(0, 3)} · {shortTime(item.startTime)}</span><div><strong>{item.subjectName}</strong><small>{item.professorName} · {item.batchName}</small></div></div>)}</div> : <p className="muted">No lectures scheduled yet.</p>}</section>
        <section className="panel"><div className="section-heading"><h2>Common tasks</h2><CalendarDays size={18} /></div><div className="quick-links"><Link to="/admin/lectures">Schedule a lecture <ArrowRight size={16} /></Link><Link to="/admin/batches">Manage batches <ArrowRight size={16} /></Link><Link to="/admin/professors">Manage professors <ArrowRight size={16} /></Link><Link to="/admin/students">Manage students <ArrowRight size={16} /></Link></div></section></div>
      </>}
    </DataState>
  </>
}
