import test from 'node:test'
import assert from 'node:assert/strict'
import { isValidAccountEmail } from './email.js'

test('account email validation accepts common institutional addresses', () => {
  for (const email of ['first.last+it@faculty.campus.example.ac.in', 'student_name@students.example.edu',
    'staff-2@college.co.uk', 'person@example.org']) {
    assert.equal(isValidAccountEmail(email), true, email)
  }
})

test('account email validation rejects missing or malformed domain labels', () => {
  for (const email of ['paras@nvn', 'name@example..edu', 'name@.example.edu', 'name@campus-.edu',
    'first..last@example.edu', 'name@example.c', 'name@example.12', 'name@@example.edu']) {
    assert.equal(isValidAccountEmail(email), false, email)
  }
})
