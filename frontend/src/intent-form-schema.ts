import { z } from 'zod'

export const intentFormSchema = z.object({
  repositoryId: z.string().uuid('Choose a connected repository.'),
  pullRequestId: z.union([z.literal(''), z.string().uuid('Choose an open pull request.')]),
  issueNumber: z.string().trim().refine(value => !value || (/^[1-9]\d*$/.test(value) && Number(value) <= 2147483647), 'Enter a positive GitHub issue number.'),
  expectedBehaviour: z.string().max(4000).optional(),
  preserveBehaviour: z.string().max(4000).optional(),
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
 }).superRefine((values, context) => {
  for (const field of ['allowedPaths', 'protectedPaths'] as const) {
    const patterns = lines(values[field])
    if (patterns.length > 100 || patterns.some(p => !validGlob(p)))
      context.addIssue({code:'custom',path:[field],message:'Use up to 100 repository-relative paths. Use ** only as a full segment. Paths cannot contain .. or backslashes.'})
  }
  if (lines(values.allowedPaths).some(p => lines(values.protectedPaths).includes(p)))
    context.addIssue({code:'custom',path:['protectedPaths'],message:'Remove identical allowed and protected patterns. Protection takes precedence.'})
  if (lines(values.protectedContracts).length > 200 || lines(values.requiredTests).length > 20)
    context.addIssue({code:'custom',path:['requiredTests'],message:'Choose at most 200 operations and 20 jobs.'})
})

export function validGlob(p:string) {
  return p.length <= 512 && new TextEncoder().encode(p).length <= 1000 && !/[\\:]/.test(p) &&
    !Array.from(p).some(c=>c.charCodeAt(0)<32 || c.charCodeAt(0)===127) &&
    (p.match(/[*?]/g)?.length ?? 0) <= 48 &&
    p.split('/').every(part=>!!part && part!=='.' && part!=='..' && (!part.includes('**') || part==='**'))
}

export type IntentFormValues = z.infer<typeof intentFormSchema>

export function lines(value: string) {
  return value.split(/\r?\n/).map((line) => line.trim()).filter(Boolean)
}
