// Status badges share the theme-aware `.badge` styles in App.css. The tone is derived from the API value
// (for example `ConfirmedViolation` → `tone-confirmed-violation`) and prefixed so it never collides with a utility class.
export function toneClass(value: unknown) {
  const text = String(value ?? '').trim() || 'neutral'
  return 'tone-' + text.replace(/([a-z0-9])([A-Z])/g, '$1-$2').replace(/[\s_]+/g, '-').toLowerCase()
}
