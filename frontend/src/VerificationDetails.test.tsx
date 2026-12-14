import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { CoverageDetails, WebhookHistory } from './VerificationDetails'
import { api } from './api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

it('shows bounded revision counts, unresolved calls and missing evidence', () => {
  const analysis = { status: 'Partial', summary: {
    risk: { requiredVerificationComplete: false },
    coverage: ['Head:csharp-unresolved-invocations'],
    stages: { Regression: 'Missing artifact' },
    headFiles: { inventory: { discovered: 8, eligible: 5, excluded: 1, unsupported: 2 },
      analysed: 4, failed: 1, unread: 0, issues: [
        { reason: 'csharp-unresolved-invocations', path: 'Tests.cs', line: 13 }
      ] }
  } }
  render(<CoverageDetails analysis={analysis}/>)
  expect(screen.getByText('Missing artifact')).toBeTruthy()
  expect(screen.getByText(/Tests.cs · line 13/)).toBeTruthy()
  expect(screen.getByText(/Base · File counts unavailable/)).toBeTruthy()
  expect(screen.getByText(/Required verification incomplete/)).toBeTruthy()
})

it('does not present an empty delivery history as healthy', async () => {
  const get = vi.spyOn(api,'webhooks').mockResolvedValue({ lastSuccess: null, recent: [] })
  render(<QueryClientProvider client={new QueryClient()}><WebhookHistory workspace="w" repo="r"/></QueryClientProvider>)
  expect(await screen.findByText(/No signed deliveries/)).toBeTruthy()
  expect(get).toHaveBeenCalledWith('w','r')
})
