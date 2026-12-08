let onUnauthorized = () => {}

export function setUnauthorizedHandler(handler) {
  onUnauthorized = handler
}

export class ApiError extends Error {
  constructor(status, payload) {
    const validation = payload?.errors && Object.values(payload.errors).flat().join(' ')
    const message = status >= 500 ? 'LectureFlow could not complete the request. Try again.' :
      typeof payload === 'string' ? payload :
      validation || payload?.detail || payload?.title ||
      ({ 400: 'Check the information and try again.', 401: 'Your session has expired. Sign in again.',
        403: 'You do not have access to this action.', 404: 'This item was not found.',
        409: 'This action conflicts with existing information.', 429: 'Too many attempts. Try again shortly.' }[status] ||
        (status === 0 ? 'Cannot reach LectureFlow. Check your connection.' : 'Something went wrong. Try again.'))
    super(message)
    this.status = status
    this.payload = payload
    this.conflicts = payload?.conflicts || []
  }
}

export async function api(path, options = {}) {
  let response
  try {
    response = await fetch('/api/' + path, { credentials: 'same-origin', ...options })
  } catch {
    throw new ApiError(0)
  }
  const type = response.headers.get('content-type') || ''
  let payload
  if (response.status !== 204) {
    payload = type.includes('json') ? await response.json().catch(() => null) : await response.text().catch(() => '')
  }
  if (!response.ok) {
    if (response.status === 401 && path !== 'auth/login' && path !== 'auth/me') onUnauthorized()
    throw new ApiError(response.status, payload)
  }
  return payload
}

export async function write(path, method, body) {
  const { requestToken } = await api('auth/csrf')
  return api(path, {
    method,
    headers: { 'X-CSRF-TOKEN': requestToken, ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  })
}

export const post = (path, body) => write(path, 'POST', body)
export const put = (path, body) => write(path, 'PUT', body)
export const patch = (path, body) => write(path, 'PATCH', body)
export const remove = path => write(path, 'DELETE')
