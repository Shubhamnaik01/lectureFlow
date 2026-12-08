import { useEffect, useState } from 'react'
import { dayName, lectureOrder, shortTime, weekdays } from '../format'
import { Button } from './UI'

export default function WeeklySchedule({ entries, onSelect }) {
  const [view, setView] = useState(() => window.matchMedia('(max-width: 760px)').matches ? 'list' : 'grid')
  useEffect(() => {
    const media = window.matchMedia('(max-width: 760px)')
    const change = event => { if (event.matches) setView('list') }
    media.addEventListener('change', change)
    return () => media.removeEventListener('change', change)
  }, [])
  const ordered = [...entries].sort(lectureOrder)
  return <section className="panel schedule-panel">
    <div className="section-heading"><div><h2>Recurring weekly timetable</h2><p className="muted">Times are institute local time. This pattern repeats each week.</p></div>
      <div className="view-switch" role="group" aria-label="Timetable view"><Button variant={view === 'grid' ? 'primary' : 'secondary'} onClick={() => setView('grid')} aria-pressed={view === 'grid'}>Week</Button><Button variant={view === 'list' ? 'primary' : 'secondary'} onClick={() => setView('list')} aria-pressed={view === 'list'}>List</Button></div>
    </div>
    {!ordered.length ? <div className="state-card">No lectures match this timetable.</div> : view === 'grid' ?
      <div className="week-scroll"><div className="week-grid">{weekdays.map((name, day) => <div className="day-column" key={name}>
        <div className="day-heading"><strong>{name}</strong><span>{ordered.filter(item => item.dayOfWeek === day).length}</span></div>
        <div className="day-slots">{ordered.filter(item => item.dayOfWeek === day).map(item => <button className="lecture-card" type="button" key={item.id} onClick={() => onSelect(item)}><span className="lecture-time">{shortTime(item.startTime)}–{shortTime(item.endTime)}</span><strong>{item.subjectName}</strong><small>{item.professorName}</small><small>{item.batchName}</small></button>)}</div>
      </div>)}</div></div> : <>
        <div className="table-wrap schedule-table"><table><thead><tr><th>Day</th><th>Time</th><th>Subject</th><th>Professor</th><th>Batch</th><th><span className="sr-only">Action</span></th></tr></thead><tbody>{ordered.map(item => <tr key={item.id}><td>{dayName(item.dayOfWeek)}</td><td>{shortTime(item.startTime)}–{shortTime(item.endTime)}</td><td>{item.subjectName}</td><td>{item.professorName}</td><td>{item.batchName}</td><td><Button variant="ghost" onClick={() => onSelect(item)}>Details</Button></td></tr>)}</tbody></table></div>
        <div className="mobile-lecture-list">{ordered.map(item => <button type="button" key={item.id} onClick={() => onSelect(item)}><span>{dayName(item.dayOfWeek)} · {shortTime(item.startTime)}–{shortTime(item.endTime)}</span><strong>{item.subjectName}</strong><small>{item.professorName} · {item.batchName}</small></button>)}</div>
      </>}
  </section>
}
