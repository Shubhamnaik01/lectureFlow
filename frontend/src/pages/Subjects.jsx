import { useState } from 'react'
import { Plus } from 'lucide-react'
import { post, put, remove } from '../api'
import { useData } from '../useData'
import { Button, Confirm, DataState, Field, Modal, Notice, PageHeader } from '../components/UI'

export default function Subjects() {
  const { data, loading, error, reload } = useData('professor/subjects')
  const [formMode, setFormMode] = useState(null)
  const [name, setName] = useState('')
  const [formError, setFormError] = useState('')
  const [confirm, setConfirm] = useState(null)
  const [confirmError, setConfirmError] = useState('')
  const [busy, setBusy] = useState(false)
  const [flash, setFlash] = useState('')
  function create() { setFormMode('create'); setName(''); setFormError('') }
  function edit(item) { setFormMode(item); setName(item.name); setFormError('') }
  async function submit(event) {
    event.preventDefault()
    if (busy) return
    if (!name.trim()) { setFormError('Subject name is required.'); return }
    setBusy(true); setFormError('')
    try {
      if (formMode === 'create') await post('professor/subjects', { name: name.trim() })
      else await put(`professor/subjects/${formMode.id}`, { name: name.trim() })
      setFlash(formMode === 'create' ? 'Subject created.' : 'Subject updated.'); setFormMode(null); reload()
    } catch (failure) { setFormError(failure.message) }
    finally { setBusy(false) }
  }
  async function deleteSubject() {
    if (!confirm || busy) return
    setBusy(true); setConfirmError('')
    try { await remove(`professor/subjects/${confirm.id}`); setFlash('Subject deleted.'); setConfirm(null); reload() }
    catch (failure) { setConfirmError(failure.message) }
    finally { setBusy(false) }
  }
  return <><PageHeader eyebrow="PROFESSOR" title="My subjects" description="Define the subjects you teach. Renaming a subject updates its name throughout your timetable." action={<Button onClick={create}><Plus size={17} /> Add subject</Button>} /><Notice kind="success">{flash}</Notice>
    <DataState loading={loading} error={error} onRetry={reload} empty={!data?.length}><div className="table-wrap"><table><thead><tr><th>Subject name</th><th><span className="sr-only">Actions</span></th></tr></thead><tbody>{data?.map(item => <tr key={item.id}><td><strong>{item.name}</strong></td><td className="table-action"><Button variant="ghost" onClick={() => edit(item)}>Edit</Button><Button variant="ghost-danger" onClick={() => { setConfirm(item); setConfirmError('') }}>Delete</Button></td></tr>)}</tbody></table></div></DataState>
    {formMode && <Modal title={formMode === 'create' ? 'Add subject' : 'Edit subject'} onClose={() => { if (!busy) setFormMode(null) }}><form className="modal-body form-stack" onSubmit={submit}><Field label="Subject name" id="name" required maxLength={150} value={name} onChange={event => setName(event.target.value)} /><Notice>{formError}</Notice><div className="actions"><Button type="button" variant="secondary" onClick={() => setFormMode(null)} disabled={busy}>Cancel</Button><Button disabled={busy}>{busy ? 'Saving…' : 'Save subject'}</Button></div></form></Modal>}
    {confirm && <Confirm title="Delete subject" message={`Delete ${confirm.name}? Subjects referenced by any lecture, including cancelled lectures, cannot be deleted.`} confirmLabel="Delete subject" busy={busy} error={confirmError} onClose={() => setConfirm(null)} onConfirm={deleteSubject} />}
  </>
}
