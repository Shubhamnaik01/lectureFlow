import { useEffect, useMemo, useState } from 'react'
import { Plus, Search } from 'lucide-react'
import { api, patch, post, put, remove } from '../api'
import { useData } from '../useData'
import { Button, Confirm, DataState, Field, Modal, Notice, PageHeader, PasswordField, SelectField, Status } from '../components/UI'
import { emailFormatMessage, isValidAccountEmail } from '../email'

const singular = { professors: 'professor', students: 'student', batches: 'batch' }
const initial = { name: '', email: '', password: '', description: '', batchId: '' }

export default function AdminDirectory({ type }) {
  const noun = singular[type]
  const { data, loading, error, reload } = useData(`admin/${type}`)
  const { data: batches, loading: batchesLoading, error: batchesError, reload: reloadBatches } = useData(type === 'students' ? 'admin/batches' : null)
  const [search, setSearch] = useState('')
  const [statusFilter, setStatusFilter] = useState('all')
  const [batchFilter, setBatchFilter] = useState('')
  const [formMode, setFormMode] = useState('')
  const [form, setForm] = useState(initial)
  const [formError, setFormError] = useState('')
  const [busy, setBusy] = useState(false)
  const [selectedId, setSelectedId] = useState(null)
  const [detail, setDetail] = useState(null)
  const [related, setRelated] = useState(null)
  const [detailError, setDetailError] = useState('')
  const [detailLoading, setDetailLoading] = useState(false)
  const [confirm, setConfirm] = useState(null)
  const [confirmError, setConfirmError] = useState('')
  const [flash, setFlash] = useState('')
  const [detailRevision, setDetailRevision] = useState(0)

  useEffect(() => {
    if (selectedId === null) return
    let active = true
    setDetailLoading(true); setDetailError(''); setRelated(null)
    const relatedPath = type === 'batches' ? `admin/batches/${selectedId}/students` :
      type === 'professors' ? `admin/professors/${selectedId}/subjects` : null
    Promise.all([api(`admin/${type}/${selectedId}`), relatedPath ? api(relatedPath) : Promise.resolve(null)])
      .then(([item, children]) => { if (active) { setDetail(item); setRelated(children) } })
      .catch(failure => { if (active) setDetailError(failure.message) })
      .finally(() => { if (active) setDetailLoading(false) })
    return () => { active = false }
  }, [selectedId, detailRevision, type])

  const filtered = useMemo(() => (data || []).filter(item => {
    const matchesText = [item.name, item.email, item.description].some(value => value?.toLowerCase().includes(search.toLowerCase()))
    return matchesText && (statusFilter === 'all' || String(item.isActive) === statusFilter) &&
      (type !== 'students' || !batchFilter || String(item.batchId) === batchFilter)
  }), [data, search, statusFilter, batchFilter, type])
  const batchName = id => batches?.find(item => item.id === id)?.name || `Batch #${id}`
  const activeBatches = batches?.filter(item => item.isActive) || []
  function openCreate() { setForm(initial); setFormError(''); setSelectedId(null); setFormMode('create') }
  function openEdit() { setForm({ ...initial, ...detail, batchId: String(detail.batchId || '') }); setFormError(''); setSelectedId(null); setFormMode('edit') }
  function openTransfer() { setForm({ ...initial, batchId: String(detail.batchId) }); setFormError(''); setSelectedId(null); setFormMode('transfer') }
  function update(key, value) { setForm(current => ({ ...current, [key]: value })) }

  async function submit(event) {
    event.preventDefault()
    if (busy) return
    const name = form.name.trim()
    if (formMode !== 'transfer' && !name) { setFormError('Name is required.'); return }
    if (type !== 'batches' && formMode !== 'transfer' && !isValidAccountEmail(form.email)) {
      setFormError(emailFormatMessage)
      return
    }
    if (formMode === 'create' && type === 'students' && !form.batchId) { setFormError('Select an active batch.'); return }
    setBusy(true); setFormError('')
    try {
      if (formMode === 'create') {
        const payload = type === 'batches' ? { name, description: form.description.trim() || null } :
          { name, email: form.email.trim(), password: form.password, ...(type === 'students' ? { batchId: Number(form.batchId) } : {}) }
        await post(`admin/${type}`, payload)
      } else if (formMode === 'edit') {
        const payload = type === 'batches' ? { name, description: form.description.trim() || null } : { name, email: form.email.trim() }
        await put(`admin/${type}/${detail.id}`, payload)
      } else {
        await patch(`admin/students/${detail.id}/batch`, { batchId: Number(form.batchId) })
      }
      setFormMode(''); setForm(initial); setFlash(`${noun[0].toUpperCase() + noun.slice(1)} ${formMode === 'create' ? 'created' : formMode === 'edit' ? 'updated' : 'transferred'} successfully.`); reload()
    } catch (failure) { setFormError(failure.message) }
    finally { setBusy(false) }
  }

  async function confirmAction() {
    if (!confirm || busy) return
    setBusy(true); setConfirmError('')
    try {
      if (confirm.action === 'delete') {
        await remove(`admin/${type}/${confirm.id}`)
        setFlash(`${confirm.name} permanently deleted.`)
      } else {
        await patch(`admin/${type}/${confirm.id}/status`, { isActive: !confirm.isActive })
        setFlash(`${confirm.name} ${confirm.isActive ? 'deactivated' : 'activated'}.`)
        setDetailRevision(value => value + 1)
      }
      setConfirm(null); reload()
    } catch (failure) { setConfirmError(failure.message) }
    finally { setBusy(false) }
  }

  const description = type === 'professors' ? 'Manage teaching accounts. Professors create their own subjects.' :
    type === 'students' ? 'Manage student accounts and batch assignments.' : 'Manage the groups that receive weekly lectures.'
  return <><PageHeader eyebrow="ADMINISTRATION" title={type[0].toUpperCase() + type.slice(1)} description={description} action={<Button onClick={openCreate}><Plus size={17} /> Add {noun}</Button>} />
    <Notice kind="success">{flash}</Notice>{type === 'students' && batchesError && <div><Notice>{batchesError}</Notice><Button variant="secondary" onClick={reloadBatches}>Retry batches</Button></div>}
    <div className="toolbar"><div className="search-box"><Search size={17} /><input aria-label={`Search ${type}`} placeholder={`Search ${type}…`} value={search} onChange={event => setSearch(event.target.value)} /></div><select aria-label="Filter by status" value={statusFilter} onChange={event => setStatusFilter(event.target.value)}><option value="all">All statuses</option><option value="true">Active</option><option value="false">Inactive</option></select>{type === 'students' && <select aria-label="Filter by batch" value={batchFilter} onChange={event => setBatchFilter(event.target.value)}><option value="">All batches</option>{batches?.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</select>}</div>
    <DataState loading={loading} error={error} onRetry={reload} empty={!data?.length}><div className="table-wrap"><table><thead><tr><th>Name</th>{type === 'batches' ? <th>Description</th> : <th>Email</th>}{type === 'students' && <th>Batch</th>}<th>Status</th><th><span className="sr-only">Actions</span></th></tr></thead><tbody>{filtered.map(item => <tr key={item.id}><td><button className="text-link" onClick={() => setSelectedId(item.id)}>{item.name}</button></td><td>{type === 'batches' ? item.description || '—' : item.email}</td>{type === 'students' && <td>{batchName(item.batchId)}</td>}<td><Status active={item.isActive} /></td><td className="table-action"><Button variant="ghost" onClick={() => setSelectedId(item.id)}>Details</Button></td></tr>)}</tbody></table>{!filtered.length && <p className="table-empty">No matching {type}.</p>}</div></DataState>
    {selectedId !== null && <Modal title={`${noun[0].toUpperCase() + noun.slice(1)} details`} onClose={() => setSelectedId(null)} wide><div className="modal-body"><DataState loading={detailLoading} error={detailError} onRetry={() => setDetailRevision(value => value + 1)}>{detail && <><dl className="detail-list"><div><dt>Name</dt><dd>{detail.name}</dd></div>{type === 'batches' ? <div><dt>Description</dt><dd>{detail.description || '—'}</dd></div> : <div><dt>Email</dt><dd>{detail.email}</dd></div>}{type === 'students' && <div><dt>Assigned batch</dt><dd>{batchName(detail.batchId)}</dd></div>}<div><dt>Status</dt><dd><Status active={detail.isActive} /></dd></div></dl>{related && <div className="related"><h3>{type === 'batches' ? 'Assigned students' : 'Professor-owned subjects'} ({related.length})</h3>{related.length ? <ul>{related.map(item => <li key={item.id}>{item.name}{item.email && <span>{item.email}</span>}</li>)}</ul> : <p className="muted">None yet.</p>}</div>}<div className="actions"><Button variant="secondary" onClick={openEdit}>Edit details</Button>{type === 'students' && <Button variant="secondary" onClick={openTransfer}>Transfer batch</Button>}<Button variant={detail.isActive ? 'danger' : 'secondary'} onClick={() => { setConfirm(detail); setSelectedId(null); setConfirmError('') }}>{detail.isActive ? 'Deactivate' : 'Activate'}</Button>{type !== 'batches' && <Button variant="danger" onClick={() => { setConfirm({ ...detail, action: 'delete' }); setSelectedId(null); setConfirmError('') }}>Delete permanently</Button>}</div></>}</DataState></div></Modal>}
    {formMode && <Modal title={`${formMode === 'create' ? 'Add' : formMode === 'edit' ? 'Edit' : 'Transfer'} ${noun}`} onClose={() => { if (!busy) setFormMode('') }}><form className="modal-body form-stack" onSubmit={submit}>{formMode !== 'transfer' && <Field label={type === 'batches' ? 'Batch name' : 'Full name'} id="name" required maxLength={type === 'batches' ? 100 : 120} value={form.name} onChange={event => update('name', event.target.value)} />}{type === 'batches' && formMode !== 'transfer' && <div className="field"><label htmlFor="description">Description</label><textarea id="description" maxLength={500} value={form.description || ''} onChange={event => update('description', event.target.value)} /></div>}{type !== 'batches' && formMode !== 'transfer' && <Field label="Email address" id="email" type="email" required maxLength={256} value={form.email} onChange={event => update('email', event.target.value)} />}{type !== 'batches' && formMode === 'create' && <><PasswordField label="Initial password" id="password" autoComplete="new-password" minLength={12} maxLength={256} required value={form.password} onChange={event => update('password', event.target.value)} /><p className="form-help">12–256 characters with uppercase, lowercase, a number and a symbol. The new user must change this password at first sign in.</p></>}{type === 'students' && ['create', 'transfer'].includes(formMode) && <SelectField label="Active batch" id="batchId" required value={form.batchId} onChange={event => update('batchId', event.target.value)}><option value="">Select a batch</option>{activeBatches.map(item => <option value={item.id} key={item.id}>{item.name}</option>)}</SelectField>}{type === 'students' && ['create', 'transfer'].includes(formMode) && !batchesLoading && !activeBatches.length && <Notice>No active batches are available. Create or activate a batch first.</Notice>}<Notice>{formError}</Notice><div className="actions"><Button variant="secondary" type="button" disabled={busy} onClick={() => setFormMode('')}>Cancel</Button><Button disabled={busy || (type === 'students' && ['create', 'transfer'].includes(formMode) && !activeBatches.length)}>{busy ? 'Saving…' : formMode === 'create' ? `Create ${noun}` : formMode === 'transfer' ? 'Transfer student' : 'Save changes'}</Button></div></form></Modal>}
    {confirm && <Confirm title={confirm.action === 'delete' ? `Delete ${noun} permanently` : `${confirm.isActive ? 'Deactivate' : 'Activate'} ${noun}`} message={confirm.action === 'delete' ? type === 'professors' ? `Permanently delete ${confirm.name} and all unused subjects? This cannot be undone. Professors with any scheduled or cancelled lecture cannot be deleted; deactivate the account instead.` : `Permanently delete ${confirm.name}'s account? The batch and its lectures remain. This cannot be undone.` : confirm.isActive ? `Change ${confirm.name} to inactive? Existing active dependencies may prevent this action.` : `Activate ${confirm.name}?`} confirmLabel={confirm.action === 'delete' ? 'Delete permanently' : confirm.isActive ? 'Deactivate' : 'Activate'} busy={busy} error={confirmError} onClose={() => { if (!busy) setConfirm(null) }} onConfirm={confirmAction} />}
  </>
}

