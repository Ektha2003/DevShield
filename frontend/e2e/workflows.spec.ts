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

test('create an intent linked to a PR and retain the selected repository',async ({page})=>{
  let submitted: Record<string,unknown> | undefined
  await workspace(page,async(route,path)=>{
    if(path.endsWith('/repositories'))return route.fulfill({json:{items:[repository],nextCursor:null}})
    if(path.endsWith('/pull-requests'))return route.fulfill({json:[{id:pull,number:12,title:'Fix tax',targetBranch:'develop'}]})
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
  await page.getByLabel(/Allowed paths/).fill('src/**')
  await page.getByRole('button',{name:'Save draft'}).click()
  await expect(page.getByRole('alert')).toContainText('Select a pull request')
  await page.getByRole('combobox',{name:'Pull request',exact:true}).selectOption(pull)
  await page.getByRole('button',{name:'Save draft'}).click()
  await expect(page).toHaveURL(new RegExp('/app/intents\\?repositoryId='+repo))
  expect(submitted).toMatchObject({pullRequestId:pull,targetBranch:'develop',definition:{allowedPaths:['src/**']}})
})

test('a preselected repository uses its default branch for an issue-linked intent',async({page})=>{
  await workspace(page,async(route,path)=>route.fulfill({json:path.endsWith('/repositories') ? {items:[repository],nextCursor:null} : []}))
  await page.goto('/app/intents/new?repositoryId='+repo)
  await expect(page.getByRole('combobox',{name:'Repository',exact:true})).toHaveValue(repo)
  await expect(page.getByRole('textbox',{name:'Target branch'})).toHaveValue('develop')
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
  await expect(page.getByText('Blocked by confirmed violations')).toBeVisible()
  await expect(page.getByText('Loading findings')).toBeVisible()
  releaseFindings()
  await expect(page.getByText('Findings could not be loaded.')).toBeVisible()
  await page.getByRole('button',{name:'Retry loading'}).click()
  await expect(page.getByText('No findings returned')).toBeVisible()
  await page.goto('/app/unknown-page')
  await expect(page.getByRole('heading',{name:'Page not found'})).toBeVisible()
})
