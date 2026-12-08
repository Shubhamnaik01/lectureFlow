import { useEffect, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { Plus, Search } from 'lucide-react'
import { api, patch, post, put } from '../api'
import { dayName, lectureOrder, shortTime, timeInput, weekdays } from '../format'
import { Button, Confirm, DataState, Field, Modal, Notice, PageHeader, SelectField, Status } from '../components/UI'

const emptyForm = { professorId: '', subjectId: '', batchId: '', dayOfWeek: '', startTime: '', endTime: '' }

export default function AdminLectures() {
  const [params, setParams] = useSearchParams()
  const [data, setData] = useState(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [revision, setRevision] = useState(0)
  const [search, setSearch] = useState('')
  const [filters, setFilters] = useState({ professorId: '', batchId: '', subjectId: '', dayOfWeek: '', status: 'Scheduled' })
  const [selected, setSelected] = useState(null)
  const [formMode, setFormMode] = useState('')
  const [form, setForm] = useState(emptyForm)
  const [formError, setFormError] = useState('')
  const [conflicts, setConflicts] = useState([])
  const [subjects, setSubjects] = useState([])
  const [subjectError, setSubjectError] = useState('')
  const [subjectsLoading, setSubjectsLoading] = useState(false)
  const [busy, setBusy] = useState(false)
  const [confirm, setConfirm] = useState(null)
  const [confirmError, setConfirmError] = useState('')
  const [flash, setFlash] = useState('')

  useEffect(() => {
    let active = true
    setLoading(true); setError('')
    Promise.all(['admin/lectures', 'admin/lectures?cancelled=true', 'admin/timetable', 'admin/professors', 'admin/batches'].map(path => api(path)))
      .then(async ([scheduled, cancelled, timetable, professors, batches]) => {
        const ownerIds = [...new Set([...scheduled, ...cancelled].map(item => item.professorId))]
        const lists = await Promise.all(ownerIds.map(id => api(`admin/professors/${id}/subjects`)))
        if (active) setData({ scheduled, cancelled, timetable, professors, batches, allSubjects: lists.flat() })
      }).catch(failure => { if (active) setError(failure.message) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [revision])

  useEffect(() => {
    const id = Number(params.get('lecture'))
    if (id && data) {
      const item = [...data.scheduled, ...data.cancelled].find(entry => entry.id === id)
      if (item) setSelected(details(item))
      setParams({}, { replace: true })
    }
  }, [params, data, setParams])

  useEffect(() => {
    if (!formMode || !form.professorId) { setSubjects([]); setSubjectError(''); return }
    let active = true
    setSubjectsLoading(true); setSubjectError('')
    api(`admin/professors/${form.professorId}/subjects`).then(items => {
      if (!active) return
      setSubjects(items)
      setForm(current => {
        if (String(current.professorId) !== String(form.professorId)) return current
        const valid = items.some(item => String(item.id) === String(current.subjectId))
        return { ...current, subjectId: valid ? current.subjectId : items.length === 1 ? String(items[0].id) : '' }
      })
    }).catch(failure => { if (active) setSubjectError(failure.message) })
      .finally(() => { if (active) setSubjectsLoading(false) })
    return () => { active = false }
  }, [form.professorId, formMode])

  const details = item => {
    if (!data) return item
    const joined = data.timetable.find(entry => entry.id === item.id)
    return { ...item, professorName: joined?.professorName || data.professors.find(p => p.id === item.professorId)?.name || `Professor #${item.professorId}`,
      batchName: joined?.batchName || data.batches.find(b => b.id === item.batchId)?.name || `Batch #${item.batchId}`,
      subjectName: joined?.subjectName || data.allSubjects.find(s => s.id === item.subjectId)?.name || `Subject #${item.subjectId}` }
  }
  const items = useMemo(() => data ? [...data.scheduled, ...data.cancelled].map(details).filter(item =>
    (filters.status === 'all' || item.status === filters.status) &&
    ['professorId', 'batchId', 'subjectId', 'dayOfWeek'].every(key => filters[key] === '' || Number(item[key]) === Number(filters[key])) &&
    [item.subjectName, item.professorName, item.batchName].some(value => value.toLowerCase().includes(search.toLowerCase()))
  ).sort(lectureOrder) : [], [data, filters, search])
  const activeProfessors = data?.professors.filter(item => item.isActive) || []
  const activeBatches = data?.batches.filter(item => item.isActive) || []
  const availableSubjects = data ? [...new Map(data.allSubjects.map(item => [item.id, item])).values()].sort((a, b) => a.name.localeCompare(b.name)) : []
  function openCreate() { setSelected(null); setForm(emptyForm); setFormError(''); setConflicts([]); setFormMode('create') }
  function openEdit(item) { setSelected(null); setForm({ professorId: String(item.professorId), subjectId: String(item.subjectId), batchId: String(item.batchId), dayOfWeek: String(item.dayOfWeek), startTime: timeInput(item.startTime), endTime: timeInput(item.endTime) }); setFormError(''); setConflicts([]); setFormMode(String(item.id)) }
  function update(key, value) { setForm(current => ({ ...current, [key]: value })) }
  function professorChanged(value) { setForm(current => ({ ...current, professorId: value, subjectId: '' })); setSubjects([]) }
  async function submit(event) {
    event.preventDefault()
    if (busy) return
    if (!form.professorId || !form.subjectId || !form.batchId || form.dayOfWeek === '' || !form.startTime || !form.endTime) { setFormError('Complete all scheduling fields.'); return }
    if (form.endTime <= form.startTime) { setFormError('End time must be later than start time.'); return }
    const payload = { professorId: Number(form.professorId), subjectId: Number(form.subjectId), batchId: Number(form.batchId), dayOfWeek: Number(form.dayOfWeek), startTime: `${form.startTime}:00`, endTime: `${form.endTime}:00` }
    setBusy(true); setFormError(''); setConflicts([])
    try {
      if (formMode === 'create') await post('admin/lectures', payload)
      else await put(`admin/lectures/${formMode}`, payload)
      setFlash(formMode === 'create' ? 'Lecture scheduled.' : 'Lecture rescheduled.'); setFormMode(''); setForm(emptyForm); setRevision(value => value + 1)
    } catch (failure) {
      setConflicts(failure.conflicts)
      setFormError(failure.status === 409 && !failure.conflicts.length ? 'This time conflicts with an existing lecture. Choose another time and try again.' : failure.message)
    } finally { setBusy(false) }
  }
  async function cancelLecture() {
    if (!confirm || busy) return
    setBusy(true); setConfirmError('')
    try { await patch(`admin/lectures/${confirm.id}/cancel`); setFlash('Lecture cancelled.'); setConfirm(null); setRevision(value => value + 1) }
    catch (failure) { setConfirmError(failure.message) }
    finally { setBusy(false) }
  }
  return <><PageHeader eyebrow="ADMINISTRATION" title="Lectures" description="Schedule, reschedule and cancel recurring weekly lectures." action={<Button onClick={openCreate}><Plus size={17} /> Schedule lecture</Button>} />
    <Notice kind="success">{flash}</Notice>
    <div className="toolbar"><div className="search-box"><Search size={17} /><input aria-label="Search lectures" placeholder="Search subject, professor or batch…" value={search} onChange={event => setSearch(event.target.value)} /></div><select aria-label="Filter status" value={filters.status} onChange={event => setFilters({ ...filters, status: event.target.value })}><option value="Scheduled">Scheduled</option><option value="Cancelled">Cancelled</option><option value="all">All statuses</option></select><select aria-label="Filter professor" value={filters.professorId} onChange={event => setFilters({ ...filters, professorId: event.target.value })}><option value="">All professors</option>{data?.professors.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</select><select aria-label="Filter batch" value={filters.batchId} onChange={event => setFilters({ ...filters, batchId: event.target.value })}><option value="">All batches</option>{data?.batches.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</select><select aria-label="Filter subject" value={filters.subjectId} onChange={event => setFilters({ ...filters, subjectId: event.target.value })}><option value="">All subjects</option>{availableSubjects.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</select><select aria-label="Filter weekday" value={filters.dayOfWeek} onChange={event => setFilters({ ...filters, dayOfWeek: event.target.value })}><option value="">All days</option>{weekdays.map((day, index) => <option value={index} key={day}>{day}</option>)}</select></div>
    <DataState loading={loading} error={error} onRetry={() => setRevision(value => value + 1)} empty={!data?.scheduled.length && !data?.cancelled.length}><div className="table-wrap"><table><thead><tr><th>Subject</th><th>Professor</th><th>Batch</th><th>Day</th><th>Time</th><th>Status</th><th><span className="sr-only">Action</span></th></tr></thead><tbody>{items.map(item => <tr key={item.id} className={item.status === 'Cancelled' ? 'row-muted' : ''}><td><button className="text-link" onClick={() => setSelected(item)}>{item.subjectName}</button></td><td>{item.professorName}</td><td>{item.batchName}</td><td>{dayName(item.dayOfWeek)}</td><td>{shortTime(item.startTime)}–{shortTime(item.endTime)}</td><td><Status cancelled={item.status === 'Cancelled'} active /></td><td><Button variant="ghost" onClick={() => setSelected(item)}>Details</Button></td></tr>)}</tbody></table>{!items.length && <p className="table-empty">No lectures match these filters.</p>}</div></DataState>
    {selected && <Modal title="Lecture details" onClose={() => setSelected(null)}><div className="modal-body"><dl className="detail-list"><div><dt>Subject</dt><dd>{selected.subjectName}</dd></div><div><dt>Professor</dt><dd>{selected.professorName}</dd></div><div><dt>Batch</dt><dd>{selected.batchName}</dd></div><div><dt>Day</dt><dd>{dayName(selected.dayOfWeek)}</dd></div><div><dt>Time</dt><dd>{shortTime(selected.startTime)}–{shortTime(selected.endTime)}</dd></div><div><dt>Status</dt><dd><Status cancelled={selected.status === 'Cancelled'} active /></dd></div></dl>{selected.status !== 'Cancelled' && <div className="actions"><Button variant="secondary" onClick={() => openEdit(selected)}>Reschedule / edit</Button><Button variant="danger" onClick={() => { setConfirm(selected); setSelected(null) }}>Cancel lecture</Button></div>}</div></Modal>}
    {formMode && <Modal title={formMode === 'create' ? 'Schedule lecture' : 'Reschedule lecture'} onClose={() => { if (!busy) setFormMode('') }} wide><form className="modal-body form-stack" onSubmit={submit}><div className="form-grid"><SelectField label="Professor" id="professorId" required value={form.professorId} onChange={event => professorChanged(event.target.value)}><option value="">Select professor</option>{activeProfessors.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</SelectField><SelectField label="Subject" id="subjectId" required value={form.subjectId} disabled={!form.professorId || subjectsLoading || !subjects.length} onChange={event => update('subjectId', event.target.value)}><option value="">{subjectsLoading ? 'Loading subjects…' : 'Select subject'}</option>{subjects.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</SelectField><SelectField label="Batch" id="batchId" required value={form.batchId} onChange={event => update('batchId', event.target.value)}><option value="">Select active batch</option>{activeBatches.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</SelectField><SelectField label="Weekday" id="dayOfWeek" required value={form.dayOfWeek} onChange={event => update('dayOfWeek', event.target.value)}><option value="">Select day</option>{weekdays.map((day, index) => <option value={index} key={day}>{day}</option>)}</SelectField><Field label="Start time" id="startTime" type="time" required value={form.startTime} onChange={event => update('startTime', event.target.value)} /><Field label="End time" id="endTime" type="time" required value={form.endTime} onChange={event => update('endTime', event.target.value)} /></div>{form.professorId && !subjectsLoading && !subjects.length && !subjectError && <Notice>The selected professor has no subjects yet. Ask them to create a subject before scheduling.</Notice>}{subjectError && <Notice>{subjectError}</Notice>}{conflicts.length > 0 && <div className="conflicts" role="alert"><strong>Scheduling conflict</strong><p>Adjust the time or resources, then try again. Your selections are preserved.</p><ul>{conflicts.map((item, index) => <li key={`${item.type}-${item.existingLectureId}-${index}`}><strong>{item.type === 'ProfessorConflict' ? 'Professor' : 'Batch'} conflict · {item.resourceName}</strong><span>{dayName(item.dayOfWeek)}, {shortTime(item.startTime)}–{shortTime(item.endTime)} · Lecture #{item.existingLectureId}</span><span>{item.explanation}</span></li>)}</ul></div>}{formError && !(conflicts.length && formError === 'This action conflicts with existing information.') && <Notice>{formError}</Notice>}<p className="form-help">Lecture times are local recurring weekly times. Availability is checked by the server when you save.</p><div className="actions"><Button variant="secondary" type="button" disabled={busy} onClick={() => setFormMode('')}>Cancel</Button><Button disabled={busy || !activeProfessors.length || !activeBatches.length || !subjects.length}>{busy ? 'Checking and saving…' : formMode === 'create' ? 'Schedule lecture' : 'Save changes'}</Button></div></form></Modal>}
    {confirm && <Confirm title="Cancel lecture" message={`Cancel ${confirm.subjectName} on ${dayName(confirm.dayOfWeek)} at ${shortTime(confirm.startTime)}? It will disappear from active timetables.`} confirmLabel="Cancel lecture" busy={busy} error={confirmError} onClose={() => setConfirm(null)} onConfirm={cancelLecture} />}
  </>
}
