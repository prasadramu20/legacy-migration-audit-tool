import { useEffect, useState } from 'react'
import { getJson, hasKey, startAudit, type AuditStatus, type FolderList } from '../api'
import { Section } from './common'
import { Icon } from './icons'

export function NewAudit({ lastRoot, onDone }: { lastRoot?: string; onDone: (scanId: string) => void }) {
  const [root, setRoot] = useState(lastRoot ?? '')
  const [status, setStatus] = useState<AuditStatus>()
  const [error, setError] = useState<string>()
  const [browsing, setBrowsing] = useState<FolderList>()
  const running = status?.state === 'running'

  // The last folder audited is offered again, once the scans are known.
  useEffect(() => { if (lastRoot) setRoot(r => r || lastRoot) }, [lastRoot])

  // An audit goes on if the page is left, so ask what is happening on coming back.
  useEffect(() => {
    if (!hasKey()) return
    const abort = new AbortController()
    getJson<AuditStatus>('/api/audits', abort.signal)
      .then(s => { if (s.state === 'running') setStatus(s) })
      .catch((e: Error) => { if (!abort.signal.aborted) setError(e.message) })
    return () => abort.abort()
  }, [])

  useEffect(() => {
    if (!running) return
    const abort = new AbortController()
    const timer = window.setInterval(() => {
      getJson<AuditStatus>('/api/audits', abort.signal)
        .then(s => {
          if (s.state === 'running') return
          setStatus(s)
          if (s.state === 'done') onDone(s.scanId!)
        })
        .catch((e: Error) => { if (!abort.signal.aborted) { setError(e.message); setStatus(undefined) } })
    }, 1000)
    return () => { window.clearInterval(timer); abort.abort() }
  }, [running, onDone])

  const run = () => {
    setError(undefined)
    setBrowsing(undefined)
    startAudit(root).then(setStatus).catch((e: Error) => setError(e.message))
  }

  const browse = (path: string) => {
    setError(undefined)
    getJson<FolderList>(`/api/folders?path=${encodeURIComponent(path)}`, new AbortController().signal)
      .then(list => { setBrowsing(list); if (list.path) setRoot(list.path) })
      // A path typed only partly, or wrong, starts again from the drives.
      .catch((e: Error) => { if (path) browse(''); else setError(e.message) })
  }

  if (!hasKey()) {
    return (
      <div className="notice">
        <strong>Audits cannot be started from this tab.</strong> Open the address that the <code>ui</code> command printed in
        your terminal; it ends in <code>?key=…</code>. <a href="#/help/start">More</a>
      </div>
    )
  }

  return (
    <Section title="Audit a folder" help="start">
      <p className="muted">The folder is only read. Nothing in it is changed, built or run, and nothing leaves this machine.</p>
      <form className="run" onSubmit={e => { e.preventDefault(); run() }}>
        <input type="text" aria-label="Folder to audit" placeholder="Full path, such as C:\code\estate" spellCheck={false}
          value={root} onChange={e => setRoot(e.target.value)} disabled={running} />
        <button type="button" disabled={running} onClick={() => browsing ? setBrowsing(undefined) : browse(root)}>
          <Icon name="folder" />{browsing ? 'Close' : 'Browse'}
        </button>
        <button type="submit" className="primary" disabled={running || !root.trim()}>Run audit</button>
      </form>

      {browsing && (
        <ul className="folders" aria-label="Folders">
          {browsing.parent !== null && <li><button type="button" onClick={() => browse(browsing.parent!)}>↑ Up one level</button></li>}
          {browsing.folders.map(f => (
            <li key={f}>
              <button type="button" onClick={() => browse(f)}>
                <Icon name="folder" />{browsing.path ? f.split(/[\\/]/).filter(Boolean).pop() : f}
              </button>
            </li>
          ))}
          {browsing.folders.length === 0 && <li className="muted">No folders in here.</li>}
        </ul>
      )}

      {running && (
        <p className="progress" role="status">
          <span className="spinner" />Auditing {status.root}. A large estate takes a while; the result opens when it is done.
        </p>
      )}
      {status?.state === 'failed' && <div className="notice error" role="alert"><strong>The audit failed.</strong> {status.error}</div>}
      {error && <div className="notice error" role="alert">{error}</div>}
    </Section>
  )
}
