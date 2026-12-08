import { useCallback, useEffect, useState } from 'react'
import { api } from './api'

export function useData(path) {
  const [data, setData] = useState(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [revision, setRevision] = useState(0)
  const reload = useCallback(() => setRevision(value => value + 1), [])
  useEffect(() => {
    if (!path) { setLoading(false); return }
    let active = true
    setLoading(true)
    setError('')
    api(path).then(value => {
      if (active) setData(value)
    }).catch(failure => {
      if (active) setError(failure.message)
    }).finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [path, revision])
  return { data, loading, error, reload }
}
