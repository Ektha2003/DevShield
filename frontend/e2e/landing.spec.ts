import { expect, test } from '@playwright/test'
import AxeBuilder from '@axe-core/playwright'

test('workspace refresh centers the spinner and label on desktop and mobile', async ({page}) => {
  let release!: () => void
  const pending = new Promise<void>(resolve => { release = resolve })
  await page.route('**/api/v1/auth/me', async route => {
    await pending
    await route.fulfill({status: 503})
  })
  try {
    await page.goto('/app', {waitUntil:'domcontentloaded'})
    await page.reload({waitUntil:'domcontentloaded'})
    const loader = page.getByRole('status').filter({hasText:'Loading workspace'})
    await expect(loader).toBeVisible()
    for (const size of [{width:1280,height:800},{width:375,height:812}]) {
      await page.setViewportSize(size)
      const offset = await loader.evaluate(element => {
        const range = document.createRange()
        range.selectNodeContents(element)
        const box = range.getBoundingClientRect()
        return Math.max(Math.abs(box.left + box.width/2 - innerWidth/2),
          Math.abs(box.top + box.height/2 - innerHeight/2))
      })
      expect(offset).toBeLessThan(3)
    }
  } finally {
    release()
  }
})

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

test('two tabs with expired access share a refresh instead of replaying the same cookie', async ({page,context})=>{
  const other = await context.newPage()
  const expired = new Set()
  let release!: () => void
  const bothExpired = new Promise<void>(resolve=>{release=resolve})
  let refreshed = false
  let attempts = 0
  await context.route('**/hubs/**', route=>route.abort())
  await context.route('**/api/v1/**',async route=>{
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/auth/me')) {
      if (refreshed) return route.fulfill({json:{id:'u',login:'dev',workspaces:[{id:'w',name:'Personal',role:'Owner'}]}})
      expired.add(route.request().frame().page())
      if (expired.size===2) release()
      await bothExpired
      return route.fulfill({status:401})
    }
    if (path.endsWith('/auth/refresh')) {
      if (++attempts>1) return route.fulfill({status:401})
      // Simulate the time between consuming a refresh token and receiving new cookies.
      await new Promise(resolve=>setTimeout(resolve,250))
      refreshed=true
      return route.fulfill({status:204})
    }
    return route.fulfill({json:path.endsWith('/installations') ? [] : {items:[],nextCursor:null}})
  })
  const tabs=[page,other]
  await Promise.all(tabs.map(tab=>tab.goto('/app/repositories')))
  await Promise.all(tabs.map(tab=>expect(tab.getByRole('heading',{name:/Connected repositories|Workspace session unavailable/})).toBeVisible()))
  expect(attempts).toBe(1)
  for(const tab of tabs) await expect(tab.getByRole('heading',{name:'Connected repositories'})).toBeVisible()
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

test('homepage uses the available width and keeps the report and navigation readable', async ({ page }) => {
  await page.route('**/api/v1/auth/**', route => route.fulfill({status:401, json:{title:'Unauthorized'}}))
  await page.goto('/')
  await page.evaluate(() => document.fonts.ready)
  const hero = page.locator('.hero')
  const preview = page.getByRole('region', {name:/Illustrative demo/})
  for (const width of [1920, 1366, 1024, 768, 390, 320]) {
    await page.setViewportSize({width, height:900})
    const box = (await hero.boundingBox())!
    expect(box.x).toBeLessThanOrEqual(44)
    expect(box.width).toBeGreaterThanOrEqual(width - 88)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
    await expect(page.getByRole('link', {name:'Docs'})).toBeVisible()
    expect(await hero.locator('.hero-copy p').evaluate(el => parseFloat(getComputedStyle(el).fontSize))).toBeGreaterThanOrEqual(18)
    expect(await preview.locator('code').last().evaluate(el => parseFloat(getComputedStyle(el).fontSize))).toBeGreaterThanOrEqual(13)
    if (process.env.HOME_SCREENSHOTS) await page.screenshot({path:process.env.HOME_SCREENSHOTS+'/'+width+'.png',fullPage:true})
  }
  await page.getByRole('link',{name:'How it works'}).click()
  await expect(page).toHaveURL(/#workflow$/)
  await expect(page.locator('#workflow')).toBeInViewport()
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

test('sync refreshes the latest report while pull request details stay open', async ({page}) => {
  let revision = 0
  const heads = ['aaaaaaaaa', 'bbbbbbbbb', 'bbbbbbbbb']
  await page.route('**/hubs/**', route => route.abort())
  await page.route('**/api/v1/**', route => {
    const {pathname} = new URL(route.request().url())
    if (pathname.endsWith('/me')) return route.fulfill({json:{login:'dev',workspaces:[{id:'w',name:'Personal',role:'Owner'}]}})
    if (pathname.endsWith('/repositories')) return route.fulfill({json:{items:[{id:'r',fullName:'dev/repo',status:'Connected'}]}})
    if (pathname.endsWith('/repositories/r/pull-requests/sync') && route.request().method() === 'POST') {
      revision++
      return route.fulfill({status:204})
    }
    const pull = {id:'p',number:1,title:'Checkout',targetBranch:'main',headSha:heads[revision]}
    if (pathname.endsWith('/pull-requests/p')) return route.fulfill({json:{
      ...pull,baseSha:revision === 2 ? 'eeeeeeeee' : 'ddddddddd',closedAtUtc:null,activeAnalysisId:'report-'+revision,
    }})
    return route.fulfill({json:[pull]})
  })
  await page.goto('/app/pull-requests')
  await page.getByRole('button',{name:'Details'}).click()
  const report = page.getByRole('link',{name:'Latest report'})
  await expect(report).toHaveAttribute('href','/app/analyses/report-0')
  for (const version of [1, 2]) {
    await page.getByRole('button',{name:'Sync from GitHub'}).click()
    await expect(page.locator('.pr-meta code')).toHaveText('bbbbbbbbb')
    await expect(report).toHaveAttribute('href','/app/analyses/report-'+version)
  }
  await expect(page.locator('.pr-dropdown')).toContainText('eeeeeeeee')
  await expect(page.getByText('Analysis available')).toBeVisible()
})
