import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { toneClass } from '../lib/tone'
import { Badge } from './ui'

describe('status badge tones', () => {
  it('maps API enum values to prefixed kebab-case tones', () => {
    expect(toneClass('ConfirmedViolation')).toBe('tone-confirmed-violation')
    expect(toneClass('IncompleteVerification')).toBe('tone-incomplete-verification')
    expect(toneClass('High')).toBe('tone-high')
    expect(toneClass('Pending review')).toBe('tone-pending-review')
    expect(toneClass('')).toBe('tone-neutral')
    expect(toneClass(null)).toBe('tone-neutral')
  })

  it('uses an explicit tone, or the text when no tone is given', () => {
    render(<><Badge tone="Failed">Run failed</Badge><Badge>Connected</Badge></>)
    expect(screen.getByText('Run failed')).toHaveClass('badge', 'tone-failed')
    expect(screen.getByText('Connected')).toHaveClass('badge', 'tone-connected')
  })
})
