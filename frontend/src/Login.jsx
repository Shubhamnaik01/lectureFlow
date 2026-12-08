import { useState } from 'react'
import { ArrowRight, Eye, EyeOff, KeyRound, LockKeyhole, Mail } from 'lucide-react'
import { useAuth } from './AuthContext'
import { useLocation } from 'react-router-dom'

export default function Login() {
  const { login } = useAuth()
  const location = useLocation()
  const [visible, setVisible] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function submit(event) {
    event.preventDefault()
    if (busy) return
    const data = new FormData(event.currentTarget)
    setBusy(true)
    setError('')
    try {
      await login(data.get('email').trim(), data.get('password'))
    } catch (failure) {
      const messages = {
        400: 'Check your details and try signing in again.',
        401: 'Unable to sign in with these credentials.',
        429: 'Too many sign-in attempts. Try again in a minute.',
      }
      setError(messages[failure.status] || 'Unable to reach the portal. Please try again.')
    } finally {
      setBusy(false)
    }
  }

  return <div className="auth-page"><header className="auth-brand"><span className="brand-mark"><KeyRound size={20} /></span>LectureFlow</header><main className="login-main">
    <section className="login-card" aria-labelledby="login-title">
      <div className="key-tile"><KeyRound size={24} /></div>
      <h1 id="login-title">Welcome back</h1>
      <p className="intro">Sign in with your institute account.</p>
      {location.state?.notice && <p role="status" className="notice-box notice-success">{location.state.notice}</p>}
      <form onSubmit={submit}>
        <label htmlFor="email">Email address</label>
        <div className="input-wrap"><Mail size={18} />
          <input id="email" name="email" type="email" placeholder="you@institute.edu" autoComplete="username" required maxLength={256} />
        </div>
        <label htmlFor="password">Password</label>
        <div className="input-wrap"><LockKeyhole size={18} />
          <input id="password" name="password" type={visible ? 'text' : 'password'} placeholder="Enter your password" autoComplete="current-password" required maxLength={256} />
          <button className="eye" type="button" aria-label={visible ? 'Hide password' : 'Show password'} aria-pressed={visible} onClick={() => setVisible(!visible)}>
            {visible ? <EyeOff size={18} /> : <Eye size={18} />}
          </button>
        </div>
        {error && <p role="alert" className="error">{error}</p>}
        <button className="primary" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}<ArrowRight size={17} /></button>
      </form>
      <p className="account-help">Need access? Contact your institute administrator.</p>
    </section>
  </main></div>
}
