import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import {
  Activity, ArrowDown, ArrowRight, Check, CircleAlert, GitCommitHorizontal,
  GitPullRequest, LockKeyhole, Network, Shield, ShieldCheck,
} from 'lucide-react'
import { api } from './api'
import './landing.css'

const steps = [
  ['Connect', 'Install the GitHub App and choose a repository.'],
  ['Define intent', 'Approve the scope of the change and the tests it needs.'],
  ['Analyze', 'Review findings and supporting evidence for each pull request.'],
  ['Resolve', 'Fix violations and check the updated report before merging.'],
]

function Brand() {
  return <Link to="/" className="brand"><span><Shield size={22} aria-hidden="true"/></span>devshield</Link>
}

function ReportPreview() {
  return <section className="preview" aria-label="Illustrative demo of a pull request report">
    <div className="preview-top">
      <span><GitPullRequest size={19}/>checkout-api <b>#284</b></span>
      <span className="demo-label">Illustrative demo</span>
    </div>
    <div className="preview-title">
      <h2>Change analysis</h2>
      <span className="risk-label"><CircleAlert size={16}/>High risk</span>
    </div>
    <div className="preview-meta">
      <span><GitCommitHorizontal size={19}/> <code>6c8a1f3</code></span>
      <span>2 findings</span><span>1 verification gap</span>
    </div>
    <article>
      <i><LockKeyhole size={20}/></i>
      <div><h3>Protected path changed</h3>
        <code>src/Payments/<wbr/>PaymentService.cs · line 42</code>
      </div>
      <strong>IntentLock</strong>
    </article>
    <article>
      <i><Network size={20}/></i>
      <div><h3>Potential downstream impact</h3>
        <code>POST /api/checkout · 2 impact paths</code>
      </div>
      <strong>CodeRipple</strong>
    </article>
    <p><CircleAlert size={18}/>Required regression test results unavailable</p>
  </section>
}

export default function Landing() {
  const me = useQuery({ queryKey: ['me'], queryFn: api.me, retry: false })
  return <div className="landing">
    <header className="landing-nav">
      <Brand/>
      <nav aria-label="Product">
        <a href="#engines">Engines</a>
        <a href="#workflow">Workflow</a>
        <a href="#security">Security</a>
        <Link to="/docs">Docs</Link>
      </nav>
      {me.data
        ? <Link className="button" to="/app">Open workspace <ArrowRight size={17}/></Link>
        : <a className="button" href="/api/v1/auth/github">Sign in with GitHub <ArrowRight size={17}/></a>}
    </header>
    <main>
      <section className="hero">
        <div className="hero-copy">
          <small className="eyebrow">Pull request intelligence</small>
          <h1>Ship changes<br/><em>with confidence.</em></h1>
          <p>Check each pull request against its approved scope, trace downstream impacts and review required test results.</p>
          <div className="hero-actions">
            {me.data
              ? <Link className="button primary" to="/app">Go to dashboard <ArrowRight size={18}/></Link>
              : <a className="button primary" href="/api/v1/auth/github">Continue with GitHub <ArrowRight size={18}/></a>}
            <a className="button" href="#workflow">How it works <ArrowDown size={17}/></a>
          </div>
          <small className="privacy"><ShieldCheck size={18}/>Repository tests run on isolated GitHub-hosted runners.</small>
        </div>
        <ReportPreview/>
      </section>
      <section className="tech" aria-label="Supported technologies">
        <span>Built for your stack</span>
        {['.NET', 'TypeScript', 'React', 'GitHub', 'OpenAPI', 'PostgreSQL'].map(name => <b key={name}>{name}</b>)}
      </section>
      <section id="engines" className="marketing">
        <small className="eyebrow">Analysis engines</small>
        <h2>What changed and what could it affect?</h2>
        <div className="engine-grid">
          <article>
            <h3><ShieldCheck/>IntentLock</h3>
            <p>Compare the changes with the approved intent. See which files, contracts or tests need attention.</p>
            <ul>
              <li>Approved paths and protected files</li>
              <li>API contracts and required regression tests</li>
              <li>Evidence tied to the exact commits</li>
            </ul>
          </article>
          <article>
            <h3><Network/>CodeRipple</h3>
            <p>Follow dependencies to see which projects and API consumers could be affected by a change.</p>
            <ul>
              <li>C# and TypeScript dependency analysis</li>
              <li>OpenAPI and EF Core migration checks</li>
              <li>Impact paths and gaps in analysis coverage</li>
            </ul>
          </article>
        </div>
      </section>
      <section id="workflow" className="marketing">
        <small className="eyebrow">Workflow</small>
        <h2>How it works</h2>
        <ol className="steps">{steps.map(([title, text], index) =>
          <li key={title}><h3><span>0{index + 1}</span>{title}</h3><p>{text}</p></li>
        )}</ol>
      </section>
      <section id="security" className="security">
        <div>
          <small className="eyebrow">Security and privacy</small>
          <h2>You choose which repositories to share.</h2>
          <p>DevShield uses scoped GitHub App access. Repository tests run on isolated GitHub-hosted runners, separate from the DevShield server.</p>
        </div>
        <ul>
          <li><ShieldCheck/>Access limited to authorized repositories</li>
          <li><Activity/>Results linked to specific commits</li>
          <li><Check/>Incomplete verification clearly identified</li>
        </ul>
      </section>
    </main>
    <footer className="landing-footer">
      <Brand/>
      <Link to="/docs">Documentation <ArrowRight size={16}/></Link>
    </footer>
  </div>
}
