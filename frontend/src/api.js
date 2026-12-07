export class ApiError extends Error {
  constructor(status) {
    super('The request could not be completed.')
    this.status = status
  }
}

export async function api(path, options) {
  const response = await fetch('/api/' + path, { credentials: 'same-origin', ...options })
  if (!response.ok) throw new ApiError(response.status)
  if (response.status !== 204) return response.json()
}

export async function post(path, body) {
  // Tokens are bound to the current identity. Acquire one immediately before each write.
  const { requestToken } = await api('auth/csrf')
  return api(path, {
    method: 'POST',
    headers: { 'X-CSRF-TOKEN': requestToken, 'Content-Type': 'application/json' },
    body: body && JSON.stringify(body),
  })
}
