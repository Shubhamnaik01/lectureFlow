import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '../AuthContext'
import { Button, Notice, PageHeader, PasswordField } from '../components/UI'

export function PasswordForm({ required = false }) {
  const { changePassword } = useAuth()
  const navigate = useNavigate()
  const [values, setValues] = useState({ currentPassword: '', newPassword: '', confirmPassword: '' })
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  async function submit(event) {
    event.preventDefault()
    if (busy) return
    if (values.newPassword !== values.confirmPassword) { setError('New passwords do not match.'); return }
    if (values.newPassword.length < 12) { setError('The new password must be at least 12 characters.'); return }
    setBusy(true); setError('')
    try {
      await changePassword(values.currentPassword, values.newPassword)
      navigate('/login', { replace: true, state: { notice: 'Password updated. Sign in with your new password.' } })
    } catch (failure) {
      setError(failure.message)
    } finally { setBusy(false) }
  }
  return <form className="form-stack" onSubmit={submit}>
    <p className="muted">{required ? 'Change your initial password to open your workspace.' : 'Changing your password signs you out of all current sessions.'}</p>
    <p className="form-help">Use 12–256 characters with uppercase and lowercase letters, a number and a symbol.</p>
    <PasswordField label="Current password" id="currentPassword" autoComplete="current-password" required maxLength={256} value={values.currentPassword} onChange={event => setValues({ ...values, currentPassword: event.target.value })} />
    <PasswordField label="New password" id="newPassword" autoComplete="new-password" required minLength={12} maxLength={256} value={values.newPassword} onChange={event => setValues({ ...values, newPassword: event.target.value })} />
    <PasswordField label="Confirm new password" id="confirmPassword" autoComplete="new-password" required minLength={12} maxLength={256} value={values.confirmPassword} onChange={event => setValues({ ...values, confirmPassword: event.target.value })} />
    <Notice>{error}</Notice>
    <div className="actions"><Button disabled={busy}>{busy ? 'Updating…' : 'Change password'}</Button></div>
  </form>
}

export default function Account() {
  const { user } = useAuth()
  return <><PageHeader eyebrow="ACCOUNT" title="Account settings" description="Your institute account and security settings." />
    <section className="panel account-panel"><h2>Profile</h2><dl className="detail-list"><div><dt>Name</dt><dd>{user.name}</dd></div><div><dt>Email</dt><dd>{user.email}</dd></div><div><dt>Role</dt><dd>{user.roles.join(', ')}</dd></div></dl></section>
    <section className="panel account-panel"><h2>Change password</h2><PasswordForm /></section>
  </>
}
