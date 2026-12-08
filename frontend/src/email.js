export const emailFormatMessage = 'Enter a valid email address with a dotted domain (for example, name@institute.edu).'

const localSymbols = "!#$%&'*+/=?^_`{|}~.-"
const asciiLetter = character => /^[A-Za-z]$/.test(character)
const asciiLetterOrDigit = character => /^[A-Za-z0-9]$/.test(character)

// Mirrors the API's DottedEmailAddressAttribute for account creation and editing.
export function isValidAccountEmail(value) {
  if (typeof value !== 'string') return false
  const email = value.trim()
  if (!email || email.length > 256) return false

  const at = email.indexOf('@')
  if (at < 1 || at !== email.lastIndexOf('@')) return false

  const local = email.slice(0, at)
  const domain = email.slice(at + 1)
  if (local.length > 64 || domain.length > 253 || local.startsWith('.') || local.endsWith('.') || local.includes('..')) return false
  if ([...local].some(character => !asciiLetterOrDigit(character) && !localSymbols.includes(character))) return false

  const labels = domain.split('.')
  if (labels.length < 2 || labels.at(-1).length < 2 || ![...labels.at(-1)].some(asciiLetter)) return false
  return labels.every(label => label.length > 0 && label.length <= 63 &&
    asciiLetterOrDigit(label[0]) && asciiLetterOrDigit(label.at(-1)) &&
    [...label].every(character => asciiLetterOrDigit(character) || character === '-'))
}
