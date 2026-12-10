import { expect, test } from '@playwright/test'
import AxeBuilder from '@axe-core/playwright'

test('public landing exposes product and sign-in entry', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.route('**/api/v1/auth/refresh', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.goto('/')
  await expect(page.getByRole('heading', { name: /ship changes/i })).toBeVisible()
  await expect(page.getByRole('link', { name: /continue with github/i })).toHaveAttribute('href', '/api/v1/auth/github')
  await expect(page.getByRole('heading', { name: 'IntentLock' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'CodeRipple' })).toBeVisible()
  await expect(page.locator('html')).toHaveCSS('background-color', 'rgb(244, 246, 251)')
})

test('public landing has no critical or serious axe violations', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.route('**/api/v1/auth/refresh', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.goto('/')
  const results = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
  expect(results.violations.filter((violation) => ['critical', 'serious'].includes(violation.impact ?? ''))).toEqual([])
})

test('protected workspace sends an expired session back to GitHub sign-in', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.route('**/api/v1/auth/refresh', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.goto('/app/onboarding')
  await expect(page.getByRole('link', { name: /continue with github/i })).toBeVisible()
  await expect(page).toHaveURL(/\/$/)
})

test('direct documentation route and refresh return the SPA page', async ({ page }) => {
  await page.goto('/docs')
  await expect(page.getByRole('heading', { name: 'DevShield documentation' })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('heading', { name: 'DevShield documentation' })).toBeVisible()
})
