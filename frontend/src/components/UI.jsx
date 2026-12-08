import { useEffect, useRef, useState } from 'react'
import { Eye, EyeOff, X } from 'lucide-react'

export function Button({ children, variant = 'primary', className = '', ...props }) {
  return <button className={`button button-${variant} ${className}`} {...props}>{children}</button>
}

export function Field({ label, id, hint, ...props }) {
  return <div className="field"><label htmlFor={id}>{label}</label><input id={id} name={id} {...props} />{hint && <small>{hint}</small>}</div>
}

export function SelectField({ label, id, children, ...props }) {
  return <div className="field"><label htmlFor={id}>{label}</label><select id={id} name={id} {...props}>{children}</select></div>
}

export function PasswordField({ label, id, ...props }) {
  const [visible, setVisible] = useState(false)
  return <div className="field"><label htmlFor={id}>{label}</label><div className="password-wrap"><input id={id} name={id} type={visible ? 'text' : 'password'} {...props} /><button type="button" aria-label={visible ? 'Hide password' : 'Show password'} aria-pressed={visible} onClick={() => setVisible(value => !value)}>{visible ? <EyeOff size={17} /> : <Eye size={17} />}</button></div></div>
}

export function Notice({ kind = 'error', children }) {
  return children ? <div className={`notice-box notice-${kind}`} role={kind === 'error' ? 'alert' : 'status'}>{children}</div> : null
}

export function DataState({ loading, error, empty, onRetry, children }) {
  if (loading) return <div className="state-card" role="status">Loading LectureFlow data…</div>
  if (error) return <div className="state-card"><Notice>{error}</Notice><Button variant="secondary" onClick={onRetry}>Try again</Button></div>
  if (empty) return <div className="state-card">No records yet.</div>
  return children
}

export function Modal({ title, onClose, children, wide = false }) {
  const panel = useRef(null)
  const close = useRef(onClose)
  close.current = onClose
  useEffect(() => {
    const previous = document.activeElement
    const focusable = () => [...panel.current.querySelectorAll('button, input, select, textarea, a[href]')].filter(item => !item.disabled)
    focusable()[0]?.focus()
    function onKey(event) {
      if (event.key === 'Escape') close.current()
      if (event.key === 'Tab') {
        const items = focusable()
        if (!items.length) return
        if (event.shiftKey && document.activeElement === items[0]) { event.preventDefault(); items.at(-1).focus() }
        if (!event.shiftKey && document.activeElement === items.at(-1)) { event.preventDefault(); items[0].focus() }
      }
    }
    document.addEventListener('keydown', onKey)
    return () => { document.removeEventListener('keydown', onKey); previous?.focus?.() }
  }, [])
  return <div className="modal-backdrop" onMouseDown={event => { if (event.target === event.currentTarget) onClose() }}>
    <section ref={panel} role="dialog" aria-modal="true" aria-label={title} className={`modal-panel ${wide ? 'modal-wide' : ''}`}>
      <header className="modal-header"><h2>{title}</h2><button type="button" aria-label="Close dialog" onClick={onClose}><X size={20} /></button></header>{children}
    </section>
  </div>
}

export function Confirm({ title, message, confirmLabel, busy, error, onConfirm, onClose }) {
  return <Modal title={title} onClose={onClose}><div className="modal-body"><p>{message}</p><Notice>{error}</Notice><div className="actions"><Button variant="secondary" type="button" onClick={onClose}>Keep current</Button><Button variant="danger" type="button" disabled={busy} onClick={onConfirm}>{busy ? 'Working…' : confirmLabel}</Button></div></div></Modal>
}

export function Status({ active, cancelled = false }) {
  return <span className={`status-pill ${cancelled ? 'status-muted' : active ? 'status-active' : 'status-muted'}`}>{cancelled ? 'Cancelled' : active ? 'Active' : 'Inactive'}</span>
}

export function PageHeader({ eyebrow, title, description, action }) {
  return <div className="page-header"><div><p className="eyebrow">{eyebrow}</p><h1>{title}</h1>{description && <p>{description}</p>}</div>{action && <div className="page-action">{action}</div>}</div>
}
