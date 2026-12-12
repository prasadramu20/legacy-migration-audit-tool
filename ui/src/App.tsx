import { useCallback, useEffect, useState } from 'react'
import { getJson, useFormats, type Report, type Scan } from './api'
import { Coverage } from './views/Coverage'
import { Dependencies } from './views/Dependencies'
import { Findings } from './views/Findings'
import { Help } from './views/Help'
import { Icon, type IconName } from './views/icons'
import { Inventory } from './views/Inventory'
import { NewAudit } from './views/NewAudit'
import { Overview } from './views/Overview'
import { Reports } from './views/Reports'
import { WavePlan } from './views/WavePlan'

const VIEWS: { id: IconName; name: string }[] = [
  { id: 'new', name: 'New audit' },
  { id: 'overview', name: 'Overview' },
  { id: 'findings', name: 'Findings' },
  { id: 'inventory', name: 'Inventory' },
  { id: 'dependencies', name: 'Dependencies' },
  { id: 'waves', name: 'Wave plan' },
  { id: 'coverage', name: 'Audit coverage' },
  { id: 'report', name: 'Report and export' },
  { id: 'help', name: 'Help' },
]

/** The address is "#/view/rest", so a view can be bookmarked and the Back button works. */
function useRoute() {
  const read = () => window.location.hash.replace(/^#\/?/, '').split('/')
  const [parts, setParts] = useState(read)
  useEffect(() => {
    const changed = () => { setParts(read()); window.scrollTo(0, 0) }
    window.addEventListener('hashchange', changed)
    return () => window.removeEventListener('hashchange', changed)
  }, [])
  const view = VIEWS.some(v => v.id === parts[0]) ? parts[0] : 'overview'
  return { view, rest: parts[1] ?? '' }
}

export function App() {
  const { view, rest } = useRoute()
  const [scans, setScans] = useState<Scan[]>()
  const [scanId, setScanId] = useState<string>()
  const [report, setReport] = useState<Report>()
  const [error, setError] = useState<string>()
  const printable = useFormats().some(f => f.preview)
  // Remembered between visits, so the choice is made once.
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('sidebar') === 'collapsed')
  useEffect(() => localStorage.setItem('sidebar', collapsed ? 'collapsed' : 'open'), [collapsed])

  // After an audit: list the scans again and show the new one.
  const audited = useCallback((id: string) => {
    getJson<Scan[]>('/api/scans', new AbortController().signal)
      .then(all => { setScans(all); setScanId(id); window.location.hash = '#/overview' })
      .catch((e: Error) => setError(e.message))
  }, [])

  useEffect(() => {
    const abort = new AbortController()
    getJson<Scan[]>('/api/scans', abort.signal)
      .then(all => { setScans(all); setScanId(all[0]?.id) })
      .catch((e: Error) => { if (!abort.signal.aborted) setError(e.message) })
    return () => abort.abort()
  }, [])

  useEffect(() => {
    if (!scanId) return
    const abort = new AbortController()
    setReport(undefined)
    setError(undefined)
    getJson<Report>(`/api/scans/${encodeURIComponent(scanId)}`, abort.signal)
      .then(setReport)
      .catch((e: Error) => { if (!abort.signal.aborted) setError(e.message) })
    return () => abort.abort()
  }, [scanId])

  const title = VIEWS.find(v => v.id === view)!.name

  return (
    <div className={collapsed ? 'app collapsed' : 'app'}>
      <a className="skip" href="#main" onClick={e => { e.preventDefault(); document.getElementById('main')?.focus() }}>Skip to content</a>
      <aside className="sidebar">
        <div className="brand">
          <span className="mark"><Icon name="logo" /></span>
          <span className="name">Migration audit<small>Legacy estate analysis</small></span>
          <button type="button" className="collapse" onClick={() => setCollapsed(c => !c)} aria-expanded={!collapsed}
            aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'} title={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}>
            <Icon name="sidebar" />
          </button>
        </div>
        <nav aria-label="Sections">
          {VIEWS.map(v => (
            <a key={v.id} href={`#/${v.id}`} aria-current={v.id === view ? 'page' : undefined} title={collapsed ? v.name : undefined}>
              <Icon name={v.id} />
              <span className="label">{v.name}</span>
              {v.id === 'findings' && report && <span className="count">{report.findings.length}</span>}
            </a>
          ))}
        </nav>
        <p className="confidential" title="Reports describe internal systems. Treat them as confidential.">
          <Icon name="lock" /><span className="label">Reports describe internal systems. Treat them as confidential.</span>
        </p>
      </aside>

      <div className="page">
        <header className="topbar">
          <h1>{title}</h1>
          {scans && scans.length > 0 && (
            <label className="scan">
              <span>Scan</span>
              <select value={scanId} onChange={e => setScanId(e.target.value)}>
                {scans.map(s => (
                  <option key={s.id} value={s.id}>{new Date(s.startedUtc).toLocaleString()} · {s.root}</option>
                ))}
              </select>
            </label>
          )}
          <a className="button primary" href="#/report"><Icon name="download" />{printable ? 'Export or print' : 'Export'}</a>
        </header>

        <main id="main" tabIndex={-1}>
          {view === 'help' ? <Help topic={rest} rules={report?.rules} />
            : view === 'new' ? <NewAudit lastRoot={scans?.[0]?.root} onDone={audited} />
            : error ? <div className="notice error" role="alert"><strong>Could not load.</strong> {error} <a href="#/help/troubleshooting">Troubleshooting</a></div>
            : scans?.length === 0 ? <div className="notice">There is no audit yet. <a href="#/new">Run your first audit</a></div>
            : !report ? <p className="muted" role="status">Loading…</p>
            : view === 'findings' ? <Findings report={report} />
            : view === 'inventory' ? <Inventory report={report} />
            : view === 'dependencies' ? <Dependencies report={report} />
            : view === 'waves' ? <WavePlan report={report} />
            : view === 'coverage' ? <Coverage report={report} />
            : view === 'report' ? <Reports report={report} />
            : <Overview report={report} />}
        </main>
      </div>
    </div>
  )
}
