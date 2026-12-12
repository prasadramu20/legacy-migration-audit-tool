import { useEffect, useRef, useState } from 'react'
import { reportUrl, type Format, type Report } from '../api'
import { Section } from './common'
import { Icon } from './icons'

export function Reports({ report }: { report: Report }) {
  const frame = useRef<HTMLIFrameElement>(null)
  const [ready, setReady] = useState<string>()
  const [formats, setFormats] = useState<Format[]>([])
  const id = report.scan.id
  const preview = formats.find(f => f.preview)

  // Which formats there are depends on the add-on packs installed.
  useEffect(() => {
    fetch('/api/formats').then(r => r.ok ? r.json() : []).then(setFormats, () => setFormats([]))
  }, [])

  return (
    <>
      <Section title="Download" help="export">
        <ul className="downloads">
          {formats.map(f => (
            <li key={f.id}>
              <a href={reportUrl(id, f.id)} download>
                <strong>{f.name}<Icon name="download" /></strong>
                <span className="muted small">{f.use}</span>
              </a>
            </li>
          ))}
        </ul>
      </Section>
      {preview && (
        <Section title="Preview and print" help="print" actions={
          <button type="button" className="primary" disabled={ready !== id} onClick={() => frame.current?.contentWindow?.print()}>
            <Icon name="print" />Print report
          </button>
        }>
          <iframe key={id} ref={frame} className="preview" title="Report preview" src={reportUrl(id, preview.id, true)}
            sandbox="allow-same-origin allow-modals" onLoad={() => setReady(id)} />
        </Section>
      )}
    </>
  )
}
