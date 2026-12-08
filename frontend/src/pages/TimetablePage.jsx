import { useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import { useData } from '../useData'
import { dayName, shortTime, weekdays } from '../format'
import { DataState, Modal, PageHeader, SelectField } from '../components/UI'
import WeeklySchedule from '../components/WeeklySchedule'

export default function TimetablePage({ role }) {
  const path = `${role.toLowerCase()}/timetable`
  const { data, loading, error, reload } = useData(path)
  const { data: professors } = useData(role === 'Admin' ? 'admin/professors' : null)
  const { data: batches } = useData(role === 'Admin' ? 'admin/batches' : null)
  const [filters, setFilters] = useState({ professorId: '', batchId: '', subjectId: '', dayOfWeek: '' })
  const [selected, setSelected] = useState(null)
  const subjects = useMemo(() => [...new Map((data || []).map(item => [item.subjectId, { id: item.subjectId, name: item.subjectName }])).values()].sort((a, b) => a.name.localeCompare(b.name)), [data])
  const entries = useMemo(() => (data || []).filter(item => Object.entries(filters).every(([key, value]) => value === '' || Number(item[key]) === Number(value))), [data, filters])
  const title = role === 'Admin' ? 'Institutional timetable' : 'My timetable'
  return <><PageHeader eyebrow={role.toUpperCase()} title={title} description="Your recurring weekly lecture schedule, shown in institute local time." />
    {role === 'Admin' && <div className="filter-panel"><SelectField label="Professor" id="professorFilter" value={filters.professorId} onChange={event => setFilters({ ...filters, professorId: event.target.value })}><option value="">All professors</option>{professors?.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</SelectField><SelectField label="Batch" id="batchFilter" value={filters.batchId} onChange={event => setFilters({ ...filters, batchId: event.target.value })}><option value="">All batches</option>{batches?.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</SelectField><SelectField label="Subject" id="subjectFilter" value={filters.subjectId} onChange={event => setFilters({ ...filters, subjectId: event.target.value })}><option value="">All subjects</option>{subjects.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</SelectField><SelectField label="Weekday" id="dayFilter" value={filters.dayOfWeek} onChange={event => setFilters({ ...filters, dayOfWeek: event.target.value })}><option value="">All days</option>{weekdays.map((name, index) => <option value={index} key={name}>{name}</option>)}</SelectField></div>}
    <DataState loading={loading} error={error} onRetry={reload}><WeeklySchedule entries={entries} onSelect={setSelected} /></DataState>
    {selected && <Modal title="Lecture details" onClose={() => setSelected(null)}><div className="modal-body"><dl className="detail-list"><div><dt>Subject</dt><dd>{selected.subjectName}</dd></div><div><dt>Professor</dt><dd>{selected.professorName}</dd></div><div><dt>Batch</dt><dd>{selected.batchName}</dd></div><div><dt>Day</dt><dd>{dayName(selected.dayOfWeek)}</dd></div><div><dt>Time</dt><dd>{shortTime(selected.startTime)}–{shortTime(selected.endTime)}</dd></div></dl>{role === 'Admin' && <Link className="button button-primary" to={`/admin/lectures?lecture=${selected.id}`}>Manage lecture</Link>}</div></Modal>}
  </>
}
