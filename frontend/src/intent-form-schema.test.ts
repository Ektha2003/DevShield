import { describe, expect, it } from 'vitest'
import { intentFormSchema, lines } from './intent-form-schema'

describe('intent form validation', () => {
  it('rejects missing repository and incomplete intent scope', () => {
    const result = intentFormSchema.safeParse({ repositoryId: '', title: 'x', description: 'short', pullRequestId: '', issueNumber: '', targetBranch: '', allowedPaths: '', protectedPaths: '', protectedContracts: '', requiredTests: '' })
    expect(result.success).toBe(false)
    if (!result.success) expect(result.error.issues.map((issue) => issue.path[0])).toEqual(expect.arrayContaining(['repositoryId', 'title', 'description', 'targetBranch', 'allowedPaths']))
  })

  it('normalises multiline path entries without inventing values', () => {
    expect(lines(' src/Checkout/**\r\n\n tests/** ')).toEqual(['src/Checkout/**', 'tests/**'])
  })

  it('rejects untrusted or incomplete OpenAPI and regression selectors', () => {
    const result = intentFormSchema.safeParse({ repositoryId: 'd6d7efbf-55f8-47cc-8f49-41e61915dd3c', title: 'Fix checkout discount', description: 'Correct the percentage discount calculation.', pullRequestId: '', issueNumber: '', targetBranch: 'main', allowedPaths: 'src/**', protectedPaths: '', protectedContracts: 'POST /orders', requiredTests: 'run npm test' })
    expect(result.success).toBe(false)
  })
})

it('allows an unlinked draft but validates optional issue and pull request references', () => {
  const draft = {repositoryId:'d6d7efbf-55f8-47cc-8f49-41e61915dd3c',title:'Update tax',description:'Adjust tax rates',targetBranch:'main',allowedPaths:'src/**',protectedPaths:'',protectedContracts:'',requiredTests:'',issueNumber:'',pullRequestId:''}
  expect(intentFormSchema.safeParse(draft).success).toBe(true)
  expect(intentFormSchema.safeParse({...draft, issueNumber:'0'}).success).toBe(false)
  expect(intentFormSchema.safeParse({...draft, issueNumber:'72'}).success).toBe(true)
  expect(intentFormSchema.safeParse({...draft, pullRequestId:'ea4a6df2-2a2d-4cf6-99ca-2582f9ea797e'}).success).toBe(true)
})
