import { useEffect, useState } from 'react'
import type { Finding, Report } from '../api'
import { DataTable, Section, Severity, SEVERITIES } from './common'

const unique = (values: string[]) => [...new Set(values)].sort()

function Filter({ label, value, options, onChange }: {
  label: string; value: string; options: [string, string][]; onChange: (value: string) => void
}) {
  return (
    <label>
      <span>{label}</span>
      <select value={value} onChange={e => onChange(e.target.value)}>
        <option value="">All</option>
        {options.map(([v, name]) => <option key={v} value={v}>{name}</option>)}
      </select>
    </label>
  )
}

export function Findings({ report }: { report: Report }) {
  const [search, setSearch] = useState('')
  const [family, setFamily] = useState('')
  const [severity, setSeverity] = useState('')
  const [category, setCategory] = useState('')
  const [selected, setSelected] = useState<Finding>()
  useEffect(() => setSelected(undefined), [report])

  const wanted = search.trim().toLowerCase()
  const rows = report.findings.filter(f =>
    (!family || f.family === family) &&
    (!severity || f.severity === severity) &&
    (!category || f.category === category) &&
    (!wanted || [f.ruleId, f.title, f.affected, f.module, f.matched, ...f.evidence.map(e => e.file)].join(' ').toLowerCase().includes(wanted)))

  return (
    <Section title={`${rows.length} of ${report.findings.length} findings`} help="findings">
      <div className="filters">
        <label className="grow">
          <span>Search</span>
          <input type="search" value={search} onChange={e => setSearch(e.target.value)} placeholder="Rule, title, type or file" />
        </label>
        <Filter label="Family" value={family} onChange={setFamily} options={[['blocker', 'Migration blockers'], ['nfr', 'NFR indicators']]} />
        <Filter label="Severity" value={severity} onChange={setSeverity} options={SEVERITIES.map(s => [s, s])} />
        <Filter label="Category" value={category} onChange={setCategory} options={unique(report.findings.map(f => f.category)).map(c => [c, c])} />
      </div>

      <DataTable
        rows={rows}
        onSelect={setSelected}
        empty={report.findings.length === 0
          ? `No finding from the ${report.rules.length} rules checked. This is not a clean bill of health: see Audit coverage.`
          : 'No finding matches these filters.'}
        columns={[
          { name: 'Rule', value: f => f.ruleId },
          { name: 'Severity', value: f => SEVERITIES.indexOf(f.severity), render: f => <Severity value={f.severity} /> },
          { name: 'Finding', value: f => f.title },
          { name: 'Affected', value: f => f.affected },
          { name: 'Module', value: f => f.module },
          { name: 'Evidence', value: f => f.evidence.length, render: f => `${f.evidence.length} · ${unique(f.evidence.map(e => e.confidence.toLowerCase())).join(', ')}` },
        ]}
      />

      {selected && <Detail finding={selected} close={() => setSelected(undefined)} />}
    </Section>
  )
}

function Detail({ finding, close }: { finding: Finding; close: () => void }) {
  useEffect(() => {
    const escape = (e: KeyboardEvent) => { if (e.key === 'Escape') close() }
    window.addEventListener('keydown', escape)
    return () => window.removeEventListener('keydown', escape)
  }, [close])

  return (
    <aside className="drawer" aria-label="Finding details">
      <header>
        <Severity value={finding.severity} />
        <strong>{finding.ruleId}</strong>
        <button type="button" onClick={close} autoFocus>Close</button>
      </header>
      <h3>{finding.title}</h3>
      <dl>
        <dt>Affected</dt><dd>{finding.affected}</dd>
        {finding.module && <><dt>Module</dt><dd>{finding.module}</dd></>}
        {finding.matched && <><dt>Matched</dt><dd>{finding.matched}</dd></>}
        <dt>Category</dt><dd>{finding.category} ({finding.family === 'nfr' ? 'NFR indicator' : 'migration blocker'})</dd>
        <dt>Remediation</dt><dd>{finding.remediation}</dd>
      </dl>
      <h3>Evidence</h3>
      <ul className="evidence">
        {/* Two matches on one line differ only by column, which is not shown. */}
        {[...new Map(finding.evidence.map(e => [`${e.file}:${e.line}:${e.member}:${e.confidence}`, e])).values()].map((e, i) => (
          <li key={i}>
            <code>{e.file}{e.line > 0 && `:${e.line}`}</code>
            {e.member && <div className="muted">in {e.member}</div>}
            <span className="tag">{e.confidence.toLowerCase()}</span>
          </li>
        ))}
      </ul>
      <p className="muted small">Fingerprint <code>{finding.fingerprint}</code></p>
    </aside>
  )
}
