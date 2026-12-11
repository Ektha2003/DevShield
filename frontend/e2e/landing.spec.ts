import { expect, test } from '@playwright/test'
import AxeBuilder from '@axe-core/playwright'

test('Install GitHub App starts a protected challenge and follows the returned URL', async ({page}) => {
  const destination = 'https://github.com/apps/devshield-codeprotection/installations/new?state=test'
  await page.route(destination, route => route.fulfill({body:'Installation fixture'}))
  await page.route('**/hubs/**', route => route.abort())
  await page.route('**/api/v1/**', route => {
    const url = new URL(route.request().url())
    if (url.pathname.endsWith('/install-url')) {
      const valid = route.request().method() === 'GET' && url.searchParams.get('workspaceId') === 'w'
        && route.request().headers()['x-devshield-csrf'] === '1'
        && url.origin === new URL(page.url()).origin
      return route.fulfill(valid ? {json:{url:destination}} : {status:403})
    }
    return route.fulfill({json:url.pathname.endsWith('/me')
      ? {id:'u',login:'dev',workspaces:[{id:'w',name:'Personal',role:'Owner'}]}
      : url.pathname.endsWith('/installations') ? [] : {items:[],nextCursor:null}})
  })
  await page.goto('/app/repositories')
  await page.getByRole('button',{name:'Install GitHub App'}).click()
  await expect(page).toHaveURL(destination)
})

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

test('protected workspace offers sign-in on the requested route', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.route('**/api/v1/auth/refresh', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{"title":"Unauthorized"}' }))
  await page.goto('/app/onboarding')
  await expect(page.getByRole('link', { name: /sign in with github/i })).toBeVisible()
  await expect(page).toHaveURL(/onboarding$/)
})

test('direct documentation route and refresh return the SPA page', async ({ page }) => {
  await page.goto('/docs')
  await expect(page.getByRole('heading', { name: 'DevShield documentation' })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('heading', { name: 'DevShield documentation' })).toBeVisible()
})

test('workspace links render their own pages in both themes and on mobile', async ({page}) => {
  await page.route('**/api/v1/**', route => route.fulfill({json: route.request().url().endsWith('/me')
    ? {login:'dev',id:'u',workspaces:[{id:'w',name:'Personal',role:'Owner'}]}
    : /trends|installations/.test(route.request().url()) ? [] : {items:[],nextCursor:null,total:0}}))
  await page.route('**/hubs/**', route => route.abort())
  await page.goto('/app')
  await expect(page.getByRole('heading',{name:'Change intelligence'})).toBeVisible()
  for (const theme of ['light','dark']) {
    await expect(page.locator('.theme-'+theme)).toBeVisible()
    const result = await new AxeBuilder({page}).withRules(['color-contrast']).analyze()
    expect.soft(result.violations.flatMap(v=>v.nodes.map(n=>n.target))).toEqual([])
    await page.getByRole('button',{name:/switch to/i}).click()
  }
  await page.getByRole('link',{name:'Repositories',exact:true}).click()
  await expect(page.getByRole('heading',{name:'Connected repositories'})).toBeVisible()
  await page.setViewportSize({width:375,height:800})
  await page.getByRole('button',{name:'Open navigation'}).click()
  await page.getByRole('link',{name:'Protection rules'}).click()
  await expect(page.getByRole('heading',{name:'Protection rules'})).toBeVisible()
  await expect(page.locator('.sidebar')).toBeHidden()
  await page.reload()
  await expect(page.getByRole('heading',{name:'Protection rules'})).toBeVisible()
})

test('owner can import a missed pull request', async ({page}) => {
  let imported=false
  await page.route('**/hubs/**',route=>route.abort())
  await page.route('**/api/v1/**',route=>{
    const req=route.request()
    const url=new URL(req.url())
    if(url.pathname.endsWith('/repositories/r/pull-requests/sync')){
      imported=req.method()==='POST' && req.headers()['x-devshield-csrf']==='1' && url.searchParams.get('workspaceId')==='w'
      return route.fulfill({status:imported?204:403})
    }
    if(url.pathname.endsWith('/me'))return route.fulfill({json:{login:'dev',workspaces:[{id:'w',name:'Personal',role:'Owner'}]}})
    if(url.pathname.endsWith('/repositories'))return route.fulfill({json:{items:[{id:'r',fullName:'dev/repo',status:'Connected'}]}})
    return route.fulfill({json:imported?[{id:'p',number:42,title:'Checkout',headSha:'abcd'}]:[]})
  })
  await page.goto('/app/pull-requests')
  await expect(page.getByText('No tracked pull requests')).toBeVisible()
  await page.getByRole('button',{name:'Sync from GitHub'}).click()
  await expect(page.getByText('#42 Checkout')).toBeVisible()
})
