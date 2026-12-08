import { PasswordForm } from './pages/Account'
import { BookOpen } from 'lucide-react'

export default function ChangePassword() {
  return <div className="auth-page"><header className="auth-brand"><span className="brand-mark"><BookOpen size={20} /></span>LectureFlow</header><main className="auth-card"><p className="eyebrow">ACCOUNT SECURITY</p><h1>Change your password</h1><PasswordForm required /></main></div>
}
