import test from 'node:test'
import assert from 'node:assert/strict'
import { api, post, remove, setUnauthorizedHandler } from './api.js'

test('API client handles cookies, CSRF, conflicts and session status', async () => {
  const previous = globalThis.fetch
  try {
    const calls = []
    globalThis.fetch = async (url, options) => {
      calls.push({ url, options })
      if (url === '/api/auth/csrf') return Response.json({ requestToken: 'test-token' })
      return new Response(null, { status: 204 })
    }
    assert.equal(await post('admin/batches', { name: 'Test batch' }), undefined)
    assert.equal(calls.length, 2)
    assert.equal(calls[1].url, '/api/admin/batches')
    assert.equal(calls[1].options.credentials, 'same-origin')
    assert.equal(calls[1].options.headers['X-CSRF-TOKEN'], 'test-token')
    assert.deepEqual(JSON.parse(calls[1].options.body), { name: 'Test batch' })

    globalThis.fetch = async () => Response.json({ conflicts: [{ type: 'BatchConflict', existingLectureId: 7 }] }, { status: 409 })
    await assert.rejects(api('admin/lectures'), error => error.status === 409 && error.conflicts[0].existingLectureId === 7)

    let expired = 0
    setUnauthorizedHandler(() => { expired++ })
    globalThis.fetch = async () => new Response(null, { status: 403 })
    await assert.rejects(api('admin/batches'), error => error.status === 403)
    assert.equal(expired, 0)
    globalThis.fetch = async () => new Response(null, { status: 401 })
    await assert.rejects(api('admin/batches'), error => error.status === 401)
    assert.equal(expired, 1)

    globalThis.fetch = async () => Response.json({ detail: 'Internal stack details' }, { status: 500 })
    await assert.rejects(api('admin/batches'), error => error.status === 500 && !error.message.includes('Internal stack'))
  } finally {
    globalThis.fetch = previous
    setUnauthorizedHandler(() => {})
  }
})

test('account deletion sends CSRF, handles 204 and preserves dependency conflicts', async () => {
  const previous = globalThis.fetch
  try {
    const calls = []
    globalThis.fetch = async (url, options) => {
      calls.push({ url, options })
      if (url === '/api/auth/csrf') return Response.json({ requestToken: 'delete-token' })
      return new Response(null, { status: 204 })
    }
    assert.equal(await remove('admin/professors/42'), undefined)
    assert.equal(calls[1].url, '/api/admin/professors/42')
    assert.equal(calls[1].options.method, 'DELETE')
    assert.equal(calls[1].options.credentials, 'same-origin')
    assert.equal(calls[1].options.headers['X-CSRF-TOKEN'], 'delete-token')
    assert.equal(calls[1].options.body, undefined)

    globalThis.fetch = async url => url === '/api/auth/csrf'
      ? Response.json({ requestToken: 'delete-token' })
      : new Response('This professor has lecture history. Keep the account inactive instead of deleting it.', { status: 409 })
    await assert.rejects(remove('admin/professors/42'), error => error.status === 409 &&
      error.message.includes('lecture history'))
  } finally {
    globalThis.fetch = previous
  }
})
