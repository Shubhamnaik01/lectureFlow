import { useState } from 'react'
import { post } from './api'
import { useAuth } from './AuthContext'

export default function ChangePassword() {
  const { logout } = useAuth()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function submit(event) {
    event.preventDefault()
    if (busy) return
    setBusy(true)
    setError('')
    const values = new FormData(event.currentTarget)
    try {
      await post('auth/change-password', {
        currentPassword: values.get('currentPassword'),
        newPassword: values.get('newPassword'),
      })
      await logout()
    } catch {
      setError('Password change failed. Check your current password and password requirements.')
    } finally {
      setBusy(false)
    }
  }

  return <main className="login-main"><section className="login-card">
    <h1>Change your password</h1>
    <p className="intro">Set a new password before opening your workspace.</p>
    <form onSubmit={submit}>
      <label htmlFor="currentPassword">Current password</label>
      <div className="input-wrap"><input id="currentPassword" name="currentPassword" type="password"
        autoComplete="current-password" required /></div>
      <label htmlFor="newPassword">New password</label>
      <div className="input-wrap"><input id="newPassword" name="newPassword" type="password"
        autoComplete="new-password" minLength={12} required /></div>
      {error && <p role="alert" className="error">{error}</p>}
      <button className="primary" disabled={busy}>{busy ? 'Updating…' : 'Change password'}</button>
    </form>
  </section></main>
}