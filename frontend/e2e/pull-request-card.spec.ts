import { test, expect, type Page } from '@playwright/test'

async function openPulls(page: Page, report: string | null | (()=>string)) {
  const pull = { id: 'p', number: 42, title: 'Recover missed open pull requests through workspace owner sync', targetBranch: 'main', headSha: 'ae122c269876' }
  await page.route('**/hubs/**', route => route.abort())
  await page.route('**/api/v1/**', route => {
    const path = new URL(route.request().url()).pathname
    let json: unknown
    if (path.endsWith('/me')) json = { login: 'dev', workspaces: [{ id:'w',name:'Engineering workspace',role:'Owner' }] }
    else if (path.endsWith('/repositories')) json = {items:[{ id:'r',fullName:'engineering/checkout-api',status:'Connected' }]}
    else if (path.endsWith('/webhooks')) json = { lastSuccess:'2026-12-15T00:00:00Z',recent:[{eventType:'push',createdAtUtc:'2026-12-15T00:00:00Z',processedAtUtc:'2026-12-15T00:00:00Z'}] }
    else if (path.endsWith('/pull-requests')) json = [pull]
    else if (path.endsWith('/pull-requests/p')) json = {...pull,baseSha:'914b6f4d9123',activeAnalysisId:typeof report==='function'?report():report,closedAtUtc:null}
    else if (path.endsWith('/analyse') && route.request().method() === 'POST') json = {id:'new-run'}
    else if (path.includes('/analyses/')) json = {id:path.split('/').at(-1),status:'Queued',progress:0,baseSha:'914b6f4d9',headSha:pull.headSha}
    else json = []
    return route.fulfill({json})
  })
  await page.goto('/app/pull-requests')
  await expect(page.getByRole('heading',{name:/Recover missed/})).toBeVisible()
}

test('an expanded card follows same-head workflow changes even without SignalR', async ({page})=>{
  await page.clock.install()
  let current='waiting'
  await openPulls(page,()=>current)
  await page.getByRole('button',{name:'Details'}).click()
  const report=page.getByRole('link',{name:'Latest report'})
  await expect(report).toHaveAttribute('href','/app/analyses/waiting')
  current='processed'
  await page.clock.fastForward(16000)
  await expect(report).toHaveAttribute('href','/app/analyses/processed')
  current='newer'
  await report.click()
  await expect(page).toHaveURL(/\/app\/analyses\/newer$/)
})

test('wide PR cards keep actions together and details in a separate dropdown', async ({page}) => {
  await page.setViewportSize({width:1920,height:900})
  await openPulls(page,'current')
  const panel = page.locator('.pull-list')
  expect((await panel.boundingBox())!.width).toBeGreaterThan(1580)
  const details = page.getByRole('button',{name:'Details'})
  await expect(details).toHaveAttribute('aria-expanded','false')
  await expect(page.getByRole('link',{name:'View on GitHub'})).toHaveAttribute('href','https://github.com/engineering/checkout-api/pull/42')
  const before = await details.boundingBox()
  await details.focus()
  await page.keyboard.press('Enter')
  await expect(page.getByText('Analysis available')).toBeVisible()
  await expect(details).toHaveAttribute('aria-expanded','true')
  expect((await details.boundingBox())!.y).toBe(before!.y)
  expect((await page.getByText('Base commit').boundingBox())!.y).toBeGreaterThan(before!.y+before!.height)
  await expect(page.getByRole('link',{name:'Latest report'})).toHaveAttribute('href','/app/analyses/current')
  if (process.env.PR_SCREENSHOTS) await page.screenshot({path:process.env.PR_SCREENSHOTS+'/wide.png',clip:{x:0,y:0,width:1920,height:580}})
  await page.keyboard.press('Escape')
  await expect(details).toBeFocused()
  await expect(page.getByText('Base commit')).toBeHidden()
  await page.getByRole('button',{name:'Switch to dark theme'}).click()
  await expect(page.getByRole('button',{name:'Switch to light theme'})).toBeVisible()
  if (process.env.PR_SCREENSHOTS) await page.screenshot({path:process.env.PR_SCREENSHOTS+'/dark.png',clip:{x:0,y:0,width:1920,height:530}})
  await page.getByRole('button',{name:'Latest report'}).click()
  await expect(page).toHaveURL(/\/app\/analyses\/current$/)
})

test('mobile actions wrap, explain a missing report and start analysis', async ({page}) => {
  await page.setViewportSize({width:390,height:844})
  await openPulls(page,null)
  await page.getByRole('button',{name:'Latest report'}).click()
  await expect(page.getByText('No analysis yet')).toBeVisible()
  if (process.env.PR_SCREENSHOTS) await page.screenshot({path:process.env.PR_SCREENSHOTS+'/mobile.png'})
  for (const width of [320,390,768,1024,1280,1440]) {
    await page.setViewportSize({width,height:844})
    expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
    if (width >= 768) {
      const sidebar = (await page.locator('.sidebar').boundingBox())!
      expect((await page.locator('.pull-list').boundingBox())!.x).toBeGreaterThan(sidebar.x + sidebar.width)
    }
    if (width===1440 && process.env.PR_SCREENSHOTS) await page.screenshot({path:process.env.PR_SCREENSHOTS+'/laptop.png',clip:{x:0,y:0,width,height:590}})
  }
  await page.getByRole('button',{name:'Analyze',exact:true}).click()
  await expect(page).toHaveURL(/\/app\/analyses\/new-run$/)
})
