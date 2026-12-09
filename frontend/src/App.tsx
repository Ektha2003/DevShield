import './App.css'

export default function App() {
  return (
    <main className="workspace">
      <header>
        <p className="brand">DevShield</p>
        <h1>Pull request change intelligence</h1>
      </header>
      <div className="engines">
        <section aria-labelledby="intentlock">
          <h2 id="intentlock">IntentLock</h2>
          <p>Verify approved change scope and required pull request checks.</p>
        </section>
        <section aria-labelledby="coderipple">
          <h2 id="coderipple">CodeRipple</h2>
          <p>Trace dependency changes and assess downstream impact.</p>
        </section>
      </div>
    </main>
  )
}
