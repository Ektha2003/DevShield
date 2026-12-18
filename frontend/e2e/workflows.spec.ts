import { expect, test, type Page, type Route } from '@playwright/test'

const repo = '11223344-5566-4788-9955-112233445566'
const w = 'first'
const pull = 'ab223344-5566-4788-9955-112233445566'
const empty = { items: [], nextCursor: null }
const repository = { id: repo, fullName: 'qa/checkout', status: 'Connected', defaultBranch:'develop' }

async function workspace(page:Page, handle:(route:Route,path:string)=>Promise<void>, role='Owner'){
  await page.route('**/hubs/**',route=>route.abort())
  await page.route('**/api/v1/**',async route=>{
    const path=new URL(route.request().url()).pathname
    if(path.endsWith('/auth/me'))return route.fulfill({json:{id:'u',login:'dev',workspaces:[
      {id:w,name:'Personal',role},{id:'second',name:'Team',role}
    ]}})
    return handle(route,path)
  })
}

test('intent wizard requires explicit suggestions and saves discovered verification selectors',async ({page})=>{
  let submitted: Record<string,unknown> | undefined
  const workflow = {id:34,name:'CI',path:'.github/workflows/test.yml',state:'active'}
  const sha = '1'.repeat(64)
  await workspace(page,async(route,path)=>{
    if(path.endsWith('/repositories'))return route.fulfill({json:{items:[repository],nextCursor:null}})
    if(path.endsWith('/options'))return route.fulfill({json:{defaultBranch:'main',branches:['main','release'],workflows:[workflow],
      pulls:[{number:12,title:'Fix tax',targetBranch:'release',headSha:'def',sourceBranch:'feature',author:'dev',eligible:true,status:'open'}]}})
    if(path.endsWith('/tree'))return route.fulfill({json:{commitSha:'abc',files:['src/Tax.cs','src/Auth.cs','openapi.yaml'],contracts:[{method:'GET',route:'/tax',path:'openapi.yaml'}]}})
    if(path.endsWith('/changes'))return route.fulfill({json:{complete:true,headSha:'def',paths:['src/Tax.cs','src/Auth.cs']}})
    if(path.endsWith('/workflow'))return route.fulfill({json:{commitSha:'abc',recipeSha256:sha,jobs:['Verify'],artifactPrefixes:['results'],runId:45}})
    if(path.endsWith('/intents')&&route.request().method()==='POST'){
      submitted=route.request().postDataJSON()
      return route.fulfill({json:{id:'intent'}})
    }
    return route.fulfill({json:[]})
  })
  await page.goto('/app/intents/new')
  await page.getByRole('combobox',{name:'Repository',exact:true}).selectOption(repo)
  await page.getByLabel('Title',{exact:true}).fill('Fix checkout tax')
  await page.getByLabel('Description').fill('Update the checkout calculation')
  await page.getByLabel('Expected behaviour').fill('Display local tax')
  await page.getByLabel('Pull request',{exact:true}).selectOption('12')
  await expect(page.getByLabel('Target branch')).toHaveValue('release')
  const next=page.getByRole('button',{name:'Continue'})
  await next.click()
  await expect(page.getByLabel('Allow src/Tax.cs')).not.toBeChecked()
  await next.click()
  await expect(page.getByRole('alert')).toContainText('Add at least one allowed path')
  await page.getByLabel('Allow src/Tax.cs').check()
  await next.click()
  await page.getByLabel('Expand src').click()
  await page.getByLabel('src/Auth.cs',{exact:true}).check()
  await page.getByLabel('Select all 1 listed operations').check()
  await page.getByLabel('GitHub Actions workflow').selectOption('34')
  await page.getByLabel('Required job').selectOption('Verify')
  await page.getByLabel('Result artifact prefix').selectOption('results')
  await page.getByRole('button',{name:'Approve baseline and require job'}).click()
  await next.click()
  await page.getByRole('button',{name:'Save draft'}).click()
  await expect(page).toHaveURL(new RegExp('/app/intents\\?repositoryId='+repo))
  expect(submitted).toMatchObject({pullRequestNumber:12,targetBranch:'release',definition:{allowedPaths:['src/Tax.cs'],protectedPaths:['src/Auth.cs'],
    expectedBehaviour:'Display local tax',protectedContracts:[{method:'GET',selector:'/tax',path:'openapi.yaml'}],
    requiredTests:[{workflowId:34,workflowPath:workflow.path,job:'Verify',artifactName:'results',recipeSha256:sha}]}})
})

test('register an unlinked draft and preview folder scope on the GitHub default branch',async({page})=>{
  let saved: unknown
  await workspace(page,async(route,path)=>{
    if(path.endsWith('/repositories'))return route.fulfill({json:{items:[repository],nextCursor:null}})
    if(path.endsWith('/options'))return route.fulfill({json:{defaultBranch:'release',branches:['release'],pulls:[],workflows:[]}})
    if(path.endsWith('/tree'))return route.fulfill({json:{files:['src/Auth.cs','src/Tax.cs'],contracts:[],commitSha:'def'}})
    if(path.endsWith('/intents') && route.request().method()==='POST'){
      saved=route.request().postDataJSON()
      return route.fulfill({json:{id:'saved'}})
    }
    return route.fulfill({json:[]})
  })
  await page.goto('/app/intents/new?repositoryId='+repo)
  await expect(page.getByLabel('Target branch')).toHaveValue('release')
  await page.getByLabel('Title',{exact:true}).fill('Review tax')
  await page.getByLabel('Description').fill('Review tax calculations')
  const next=page.getByRole('button',{name:'Continue'})
  await next.click()
  await page.getByLabel('src/**',{exact:true}).check()
  await expect(page.getByText(/2 matches/)).toBeVisible()
  await next.click()
  await page.getByLabel('Search Protected paths').fill('Auth')
  await page.getByLabel('src/Auth.cs',{exact:true}).check()
  await expect(page.getByText(/protection wins/)).toBeVisible()
  await expect(page.getByText('Not configured',{exact:true})).toBeVisible()
  await next.click()
  await page.getByRole('button',{name:'Save draft'}).click()
  await expect.poll(()=>saved).toMatchObject({pullRequestId:null,issueNumber:null,targetBranch:'release',definition:{allowedPaths:['src/**'],protectedPaths:['src/Auth.cs']}})
})

test('mobile review of an active version preserves its protected rules and test baseline',async({page})=>{
  const hash = 'b'.repeat(64)
  const definition = {
    allowedPaths:['src/**'],protectedPaths:['src/Auth.cs'],
    protectedContracts:[{method:'GET',selector:'/tax',path:'openapi.yaml',type:'ProtectedApiContract',severity:'Critical'}],
    requiredTests:[{workflowId:34,workflowPath:'.github/workflows/test.yml',recipeSha256:hash,job:'Verify',artifactName:null}],
    behaviourAssertions:[{type:'BehaviourAssertion',assertion:'json-equals',path:'config.json',selector:'/mode',expected:true}],
  }
  let saved:unknown
  await page.setViewportSize({width:390,height:844})
  await workspace(page,async(route,path)=>{
    if(path.endsWith('/repositories'))return route.fulfill({json:{items:[repository],nextCursor:null}})
    if(path.endsWith('/options'))return route.fulfill({json:{defaultBranch:'main',branches:['main'],pulls:[],workflows:[]}})
    if(path.endsWith('/tree'))return route.fulfill({json:{commitSha:'abc',files:['src/Auth.cs'],contracts:[]}})
    if(path.endsWith('/intents/revision')){
      if(route.request().method()==='PUT') saved=route.request().postDataJSON()
      return route.fulfill({json:{id:'revision',repositoryId:repo,pullRequestId:pull,status:'Active',version:2,
        title:'Tax change',description:'Preserve existing policy',targetBranch:'release',definition}})
    }
    if(path.endsWith('/pull-requests/'+pull))return route.fulfill({json:{id:pull,number:5}})
    return route.fulfill({json:[]})
  })
  await page.goto('/app/intents/revision/edit')
  await expect(page.getByText(/Version 2 remains active/)).toBeVisible()
  await page.getByLabel('Title',{exact:true}).fill('Clarify tax change')
  for(let i=0;i<3;i++)await page.getByRole('button',{name:'Continue'}).click()
  await expect(page.getByRole('button',{name:'Save new version'})).toBeVisible()
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await page.getByRole('button',{name:'Save new version'}).click()
  await expect.poll(()=>saved).toMatchObject({pullRequestId:pull,title:'Clarify tax change',targetBranch:'release',definition})
})

test('graph search and impact filters keep intermediate nodes and theme labels readable',async({page})=>{
  const nodes=['Checkout','Service','API','Unrelated'].map(id=>({id,label:id,kind:'Class',path:id+'.cs',side:'head'}))
  const edges=[{sourceId:'Checkout',targetId:'Service',kind:'Calls'},{sourceId:'Service',targetId:'API',kind:'Calls'}]
  await workspace(page,async(route)=>route.fulfill({json:{graph:{nodes,edges,paths:[{rootId:'Checkout',nodeId:'API',steps:edges}],truncated:false}}}))
  await page.goto('/app/graph/run')
  await expect(page.getByText('4/4 nodes')).toBeVisible()
  await page.getByLabel('Impact paths only').check()
  await expect(page.getByText('3/4 nodes')).toBeVisible()
  await page.getByLabel('Search graph').fill('Service')
  const label=page.locator('.graph-node b').filter({hasText:'Service'})
  await expect(label).toBeVisible()
  await expect(label).toHaveCSS('color','rgb(23, 32, 51)')
  await page.getByRole('button',{name:/Switch to dark theme/i}).click()
  await expect(label).toHaveCSS('color','rgb(230, 234, 242)')
})

test('historical webhook reports lead to the current report and exact verified workflow attempt',async({page})=>{
  const common={repositoryFullName:repository.fullName,repositoryId:repo,pullRequestId:pull,headSha:'abc123',baseSha:'def456',summary:null}
  await workspace(page,(route,path)=>{
    if(path.endsWith('/waiting'))return route.fulfill({json:{...common,id:'waiting',status:'Cancelled',supersededAtUtc:'2026-12-18T11:00:00Z'}})
    if(path.endsWith('/pull-requests/'+pull))return route.fulfill({json:{...common,id:pull,activeAnalysisId:'verified',closedAtUtc:null}})
    if(path.endsWith('/verified'))return route.fulfill({json:{...common,id:'verified',status:'Partial',checkConclusion:'Neutral'}})
    if(path.endsWith('/regression-results'))return route.fulfill({json:{required:[],verified:path.includes('/verified/')?
      [{job:'Checkout',jobId:17,runId:123,attempt:2,headSha:common.headSha,conclusion:'Success'},
       {job:'Stale',jobId:18,runId:456,attempt:1,headSha:'another',conclusion:'Success'}]:[]}})
    if(path.endsWith('/findings')||path.endsWith('/repositories'))return route.fulfill({json:empty})
    return route.fulfill({json:{changes:[]}})
  })
  await page.goto('/app/analyses/waiting')
  await expect(page.getByText(/This report is historical/)).toBeVisible()
  await page.getByRole('link',{name:'View latest report'}).click()
  await expect(page).toHaveURL(/\/app\/analyses\/verified$/)
  await expect(page.getByRole('link',{name:'Run 123 · attempt 2'})).toHaveAttribute('href','https://github.com/qa/checkout/actions/runs/123/attempts/2')
  await expect(page.getByRole('link',{name:/Run 456/})).toHaveCount(0)
  await expect(page.getByText('Test evidence for a different commit was excluded.')).toBeVisible()
})

test('completed report refreshes a pending GitHub publication without reloading',async({page})=>{
  let reads=0
  await workspace(page,async(route,path)=>{
    if(path.endsWith('/publication'))return route.fulfill({json:{
      id:'publication',headSha:'abc123',baseSha:'def456',status:'Partial',progress:100,summary:null,
      ...(reads++===0 ? {checkState:'Pending'} : {checkState:'Published',checkConclusion:'Neutral'}),
    }})
    if(path.endsWith('/findings')||path.endsWith('/repositories'))return route.fulfill({json:empty})
    if(path.endsWith('/regression-results'))return route.fulfill({json:{required:[],verified:[]}})
    return route.fulfill({json:{changes:[]}})
  })
  await page.goto('/app/analyses/publication')
  await expect(page.getByText(/GitHub check Pending/)).toBeVisible()
  await expect(page.getByText(/GitHub check Neutral/)).toBeVisible({timeout:12000})
})

test('failed verification stays visible and retry opens its new report',async({page})=>{
  const run={id:'old',headSha:'cafe123',baseSha:'abcd123',status:'Failed',progress:100,summary:null}
  await workspace(page,async(route,path)=>{
    if(path.endsWith('/old/retry'))return route.fulfill({status:202,json:{...run,id:'new',status:'Queued'}})
    if(path.endsWith('/old'))return route.fulfill({json:run})
    if(path.endsWith('/new'))return route.fulfill({json:{...run,id:'new',status:'Queued',progress:0}})
    if(path.endsWith('/findings'))return route.fulfill({status:403,json:{title:'Forbidden'}})
    if(path.endsWith('/regression-results'))return route.fulfill({json:{required:[],verified:[]}})
    return route.fulfill({json:{changes:[]}})
  })
  await page.goto('/app/analyses/old?workspaceId=second')
  await expect(page.getByLabel('Workspace',{exact:true})).toHaveValue('second')
  await expect(page.getByText('Findings could not be loaded.')).toBeVisible()
  await expect(page.getByText('No findings returned')).toHaveCount(0)
  await page.getByRole('button',{name:'Retry',exact:true}).click()
  await expect(page).toHaveURL(/\/app\/analyses\/new$/)
  await expect(page.getByRole('button',{name:'Cancel'})).toBeVisible()
  await expect(page.getByRole('button',{name:'Retry',exact:true})).toHaveCount(0)
})

test('empty workspace gives intent and rule authors a way to connect a repository',async({page})=>{
  await workspace(page,route=>route.fulfill({json:empty}))
  for(const path of ['intents','rules','pull-requests']){
    await page.goto('/app/'+path)
    await expect(page.getByRole('link',{name:'Connect a repository'})).toBeVisible()
    await expect(page.getByRole('status')).toHaveCount(0)
  }
})

test('configuration rules include a JSON pointer',async({page})=>{
  let submitted: unknown
  await workspace(page,(route,path)=>{
    if(path.endsWith('/repositories'))return route.fulfill({json:{items:[repository],nextCursor:null}})
    if(route.request().method()==='POST')submitted=route.request().postDataJSON()
    return route.fulfill({json:[]})
  })
  await page.goto('/app/rules')
  await page.getByLabel('Rule name').fill('Protect checkout mode')
  await page.getByLabel('Rule type').selectOption('ProtectedConfiguration')
  await page.getByLabel('Repository-relative path').fill('settings.json')
  await page.getByLabel('JSON pointer').fill('/checkout/mode')
  await page.getByRole('button',{name:'Create rule'}).click()
  await expect.poll(()=>submitted).toMatchObject({rule:{type:'ProtectedConfiguration',selector:'/checkout/mode',path:'settings.json'}})
})

test('owners can revalidate a single connection without disconnecting', async ({page})=>{
  const writes:unknown[]=[]
  await workspace(page,(route,path)=>{
    if(route.request().method()!=='GET'){
      writes.push([route.request().method(),path,route.request().postDataJSON()])
      return route.fulfill({json:repository})
    }
    if(path.endsWith('/github/installations'))return route.fulfill({json:[{id:'verified',accountLogin:'qa',suspended:false}]})
    if(path.endsWith('/verified/repositories'))return route.fulfill({json:[{...repository,id:123}]})
    return route.fulfill({json:{items:[repository],nextCursor:null}})
  })
  await page.goto('/app/repositories')
  await page.getByRole('button',{name:'Refresh connection'}).click()
  await expect(page.getByText('GitHub connection verified for qa/checkout.')).toBeVisible()
  expect(writes).toEqual([['POST','/api/v1/repositories',{workspaceId:w,installationId:'verified',gitHubRepositoryId:123}]])
})

test('a repeated scan explains why a previous partial snapshot is reused', async ({page})=>{
  const existing = {id:'previous',status:'Partial',progress:100,commitSha:'abc123456789',createdAtUtc:'2026-12-11T03:00:00Z'}
  await workspace(page,(route,path)=>{
    if(path.endsWith('/scan'))return route.fulfill({status:202,json:existing})
    if(path.endsWith('/scans'))return route.fulfill({json:{items:[existing],nextCursor:null}})
    if(path.endsWith('/endpoints')||path.endsWith('/files'))return route.fulfill({json:{scanId:existing.id,page:empty}})
    return route.fulfill({json:repository})
  })
  await page.goto('/app/repositories/'+repo)
  await page.getByRole('button',{name:'Scan',exact:true}).click()
  await expect(page.getByText('No new commit. Reusing the partial scan for abc123456.')).toBeVisible()
  await expect(page.getByRole('progressbar')).toHaveCount(1)
})

test('repository actions stay together and scan bars follow the API on desktop and mobile', async ({page})=>{
  const completed = {id:'previous', status:'Completed', progress:100, commitSha:'abc123456789', createdAtUtc:'2026-12-11T03:00:00Z'}
  const current = {...completed, id:'latest', status:'Running', progress:42, commitSha:'def456789012'}
  let started = false
  await workspace(page, async (route,path)=>{
    if(path.endsWith('/scan') && route.request().method()==='POST'){
      started = true
      return route.fulfill({status:202,json:current})
    }
    if(path.endsWith('/scans'))return route.fulfill({json:{items:started?[current,completed]:[completed],nextCursor:null}})
    if(path.endsWith('/endpoints')||path.endsWith('/files'))return route.fulfill({json:{scanId:'previous',page:empty}})
    return route.fulfill({json:repository})
  })
  await page.goto('/app/repositories/'+repo)
  const actions = page.getByRole('group',{name:'Repository actions'})
  const scan = actions.getByRole('button',{name:'Scan'})
  const disconnect = actions.getByRole('button',{name:'Disconnect'})
  await expect(page.getByRole('progressbar',{name:/abc123456/})).toHaveJSProperty('value',100)
  await scan.click()
  await expect(page.getByText('Scan request accepted for def456789.')).toBeVisible()
  await expect(page.getByRole('progressbar',{name:/def456789/})).toHaveJSProperty('value',42)
  await expect(page.getByText('Running',{exact:true})).toBeVisible()
  for (const width of [1440, 768, 375, 320]) {
    await page.setViewportSize({width,height:850})
    const left = await scan.boundingBox()
    const right = await disconnect.boundingBox()
    expect(right!.x - left!.x - left!.width).toBeCloseTo(8,0)
    expect(right!.y).toBeCloseTo(left!.y,0)
    expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
  }
  await page.getByRole('button',{name:'Open navigation'}).click()
  await page.getByRole('button',{name:'Switch to dark theme'}).click()
  await page.getByRole('button',{name:'Close menu'}).press('Enter')
  await expect(page.getByRole('button',{name:'Close menu'})).toHaveCount(0)
  await expect(page.getByRole('progressbar',{name:/def456789/})).toBeVisible()
})

test('scan history and inventory load independently and use a pinned scan for pagination',async({page})=>{
  await workspace(page,(route,path)=>{
    if(path.endsWith('/scans'))return route.fulfill({json:{items:[{id:'snapshot',status:'Completed',commitSha:'123abc',progress:100,createdAtUtc:'2026-12-11'}],nextCursor:null}})
    if(path.endsWith('/endpoints'))return route.fulfill({json:{scanId:'snapshot',page:empty}})
    if(path.endsWith('/files')){
      const params=new URL(route.request().url()).searchParams
      if(params.get('scanId')!=='snapshot')return route.fulfill({status:400})
      const second=params.has('cursor')
      return route.fulfill({json:{scanId:'snapshot',page:{items:[{id:second?'b':'a',path:second?'B.cs':'A.cs',kind:'CSharp',byteCount:5}],nextCursor:second?null:'next'}}})
    }
    return route.fulfill({json:repository})
  },'Developer')
  await page.goto('/app/repositories/'+repo)
  await expect(page.getByText('A.cs')).toBeVisible()
  await page.getByRole('button',{name:'Load more files'}).click()
  await expect(page.getByText('B.cs')).toBeVisible()
  await expect(page.getByRole('button',{name:'Disconnect'})).toHaveCount(0)
})

test('owner can return to repositories after GitHub rejects the App credentials', async ({page}) => {
  await workspace(page, async (route, path) => {
    if (path.endsWith('/claims/start')) return route.fulfill({json: {url: '/auth/error?reason=app-client'}})
    return route.fulfill({json: path.endsWith('/repositories') ? empty : []})
  })
  await page.goto('/app/repositories')
  const link = page.getByRole('button', {name: 'Link an existing installation'})
  await link.click()
  await expect(page.getByRole('alert')).toContainText('GitHub:AppClientSecret')
  await page.getByRole('link', {name: 'Return to repositories'}).click()
  await expect(link).toBeEnabled()
})

test('owner links an existing installation, connects a repository and reviews its imported PR',async({page})=>{
  let signedIn=false
  let linked=false
  let connected=false
  let findingReads=0
  let releaseFindings!:()=>void
  const firstResponse=new Promise<void>(resolve=>{releaseFindings=resolve})
  await page.route('**/hubs/**',route=>route.abort())
  await page.route('**/api/v1/**',async route=>{
    const request=route.request()
    const path=new URL(request.url()).pathname
    if(path.endsWith('/auth/github')){
      signedIn=true
      return route.fulfill({status:302,headers:{Location:'/app/repositories'}})
    }
    if(path.endsWith('/auth/me'))return route.fulfill(signedIn ?
      {json:{id:'u',login:'dev',workspaces:[{id:w,name:'Personal',role:'Owner'}]}} : {status:401})
    if(path.endsWith('/auth/refresh'))return route.fulfill({status:401})
    if(path.endsWith('/claims/start'))return route.fulfill({json:{url:'/app/repositories?github=claim'}})
    if(path.endsWith('/claims'))return route.fulfill({json:[{id:202,login:'qa'}]})
    if(path.endsWith('/claims/202')){linked=true;return route.fulfill({status:204})}
    if(path.endsWith('/installations'))return route.fulfill({json:linked?[{id:'local',accountLogin:'qa',suspended:false}]:[]})
    if(path.endsWith('/installations/local/repositories'))return route.fulfill({json:[{id:301,fullName:repository.fullName}]})
    if(path.endsWith('/repositories') && request.method()==='POST'){
      connected=true
      return route.fulfill({json:repository})
    }
    if(path.endsWith('/repositories'))return route.fulfill({json:{items:connected?[repository]:[],nextCursor:null}})
    if(path.endsWith('/pull-requests'))return route.fulfill({json:connected?[{id:pull,number:12,title:'Fix tax',headSha:'a123',targetBranch:'develop'}]:[]})
    if(path.endsWith('/analyse'))return route.fulfill({status:202,json:{id:'run'}})
    if(path.endsWith('/analyses/run'))return route.fulfill({json:{id:'run',baseSha:'b123',headSha:'a123',status:'Partial',summary:{
      intentStatus:'Blocked',coverage:['Pending tests'],risk:{level:'High',confirmed:1,potential:0,incomplete:1,requiredVerificationComplete:false}
    }}})
    if(path.endsWith('/findings')){
      if(++findingReads===1){await firstResponse;return route.fulfill({status:403,json:{title:'Forbidden'}})}
      return route.fulfill({json:empty})
    }
    return route.fulfill({json:path.endsWith('/regression-results')?{required:[],verified:[]}:{changes:[]}})
  })
  await page.goto('/')
  await page.getByRole('link',{name:'Sign in with GitHub',exact:true}).first().click()
  await page.getByRole('button',{name:'Link an existing installation'}).click()
  await page.getByRole('button',{name:'Link qa',exact:true}).click()
  await expect(page.getByRole('status').filter({hasText:'GitHub installation linked'})).toBeVisible()
  await page.getByRole('button',{name:'Connect',exact:true}).click()
  await expect(page.getByRole('link').filter({hasText:repository.fullName})).toBeVisible()
  await page.getByRole('link',{name:'Pull requests',exact:true}).click()
  await page.getByRole('button',{name:'Analyze',exact:true}).click()
  await expect(page.getByText('High risk',{exact:true})).toHaveClass(/badge tone-high/)
  await expect(page.getByText('Confirmed policy violations')).toBeVisible()
  await expect(page.getByText('Loading findings')).toBeVisible()
  releaseFindings()
  await expect(page.getByText('Findings could not be loaded.')).toBeVisible()
  await page.getByRole('button',{name:'Retry loading'}).click()
  await expect(page.getByText('No findings returned')).toBeVisible()
  await page.goto('/app/unknown-page')
  await expect(page.getByRole('heading',{name:'Page not found'})).toBeVisible()
})
