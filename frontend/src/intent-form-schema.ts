import { z } from 'zod'

export const intentFormSchema = z.object({
  repositoryId: z.string().uuid('Choose a connected repository.'),
  pullRequestId: z.union([z.literal(''), z.string().uuid('Choose an open pull request.')]),
  issueNumber: z.string().trim().refine(value => !value || (/^[1-9]\d*$/.test(value) && Number(value) <= 2147483647), 'Enter a positive GitHub issue number.'),
  title: z.string().trim().min(3, 'Title must contain at least 3 characters.').max(160),
  description: z.string().trim().min(8, 'Describe the change in at least 8 characters.').max(4000),
  targetBranch: z.string().trim().min(1, 'Target branch is required.').max(255),
  allowedPaths: z.string().trim().min(1, 'Add at least one allowed path.'),
  protectedPaths: z.string(),
  protectedContracts: z.string().superRefine((value, context) => {
    lines(value).forEach((entry) => {
      if (!/^(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS|TRACE)\s+\/\S+\s*\|\s*\S+\.(json|ya?ml)$/i.test(entry)) {
        context.addIssue({ code: 'custom', message: 'Use METHOD /route | path/to/openapi.json (or YAML).', path: [] })
      }
    })
  }),
  requiredTests: z.string().superRefine((value, context) => {
    lines(value).forEach((entry) => {
      const [workflowId, workflowPath, recipeSha256, job, artifact, ...extra] = entry.split('|').map((part) => part.trim())
      if (!/^\d+$/.test(workflowId ?? '') || Number(workflowId) <= 0 || !Number.isSafeInteger(Number(workflowId)) || !/^\.github\/workflows\/[^/]+\.ya?ml$/.test(workflowPath ?? '') || extra.length || (artifact && !/^[a-zA-Z0-9_-]{1,80}$/.test(artifact)) || !/^[a-f0-9]{64}$/i.test(recipeSha256 ?? '') || !job) {
        context.addIssue({ code: 'custom', message: 'Use workflow ID | .github/workflows/path.yml | recipe SHA-256 | job name | optional artifact.', path: [] })
      }
    })
  }),
}).refine(values => !!values.pullRequestId || !!values.issueNumber, {
  path: ['pullRequestId'], message: 'Select a pull request or enter a GitHub issue number.',
})

export type IntentFormValues = z.infer<typeof intentFormSchema>

export function lines(value: string) {
  return value.split(/\r?\n/).map((line) => line.trim()).filter(Boolean)
}
