import type { Report } from '../api'
import { Icon, type IconName } from './icons'
import { Band, DataTable, Section, SEVERITIES } from './common'

export function Overview({ report }: { report: Report }) {
  const blockers = report.findings.filter(f => f.family !== 'nfr')
  const nfr = report.findings.filter(f => f.family === 'nfr')
  const sized = report.modules.filter(m => m.loc !== 'unknown')
  const lines = sized.reduce((sum, m) => sum + Number(m.loc), 0)
  const waves = [...new Set(report.assessments.map(a => a.wave))].sort((a, b) => a - b)
  const risks = [...report.assessments]
    .sort((a, b) => Number(b.riskScore) - Number(a.riskScore) || a.module.localeCompare(b.module))
    .slice(0, 5)
  const categories = [...new Set(report.rules.filter(r => r.family === 'nfr').map(r => r.category))].sort()
  const name = report.scan.root.split(/[\\/]/).filter(Boolean).pop() ?? report.scan.root
  const plural = (count: number, word: string) => `${count} ${word}${count === 1 ? '' : 's'}`

  const stats: { name: string; value: string; icon: IconName; note?: string; tone?: string }[] = [
    { name: 'Modules', value: String(report.modules.length), icon: 'inventory' },
    {
      name: 'Lines of code', value: sized.length ? lines.toLocaleString() : 'unknown', icon: 'code',
      note: sized.length && sized.length < report.modules.length ? `known for ${sized.length} of ${report.modules.length} modules` : undefined,
    },
    { name: 'Migration blockers', value: String(blockers.length), icon: 'findings', tone: 'red' },
    { name: 'NFR indicators', value: categories.length ? String(nfr.length) : 'not assessed', icon: 'gauge', tone: 'amber' },
    { name: 'Migration waves', value: String(waves.length), icon: 'waves', tone: 'green' },
    { name: 'Diagnostics', value: String(report.diagnostics.length), icon: 'eye', note: 'not or partly analysed' },
  ]

  return (
    <>
      <div className="hero">
        <div>
          <p className="eyebrow">Estate audit · .NET Framework to .NET 10</p>
          <h2>{name}</h2>
          <p>
            {plural(blockers.length, 'migration blocker')} across {plural(report.modules.length, 'module')}, planned
            in {plural(waves.length, 'wave')}. Scanned {new Date(report.scan.startedUtc).toLocaleString()}.
          </p>
        </div>
        <div className="hero-actions">
          <a className="button primary" href="#/findings"><Icon name="findings" />Review findings</a>
          <a className="button" href="#/report"><Icon name="download" />Get the report</a>
        </div>
      </div>

      <div className="stats">
        {stats.map(s => (
          <div className={`stat ${s.tone ?? ''}`} key={s.name}>
            <span className="chip"><Icon name={s.icon} /></span>
            <div>
              <div className="value">{s.value}</div>
              <div className="label">{s.name}</div>
              {s.note && <div className="muted small">{s.note}</div>}
            </div>
          </div>
        ))}
      </div>

      <div className="columns">
        <Section title="Blockers by severity" help="findings">
          <Donut counts={SEVERITIES.map(s => ({ name: s, count: blockers.filter(f => f.severity === s).length }))} />
        </Section>
        <Section title="NFR readiness" help="nfr">
          {categories.length === 0 && <p className="muted">Not assessed: no NFR rules are installed.</p>}
          <ul className="categories">
            {categories.map(c => {
              const checked = report.rules.filter(r => r.family === 'nfr' && r.category === c).length
              const found = nfr.filter(f => f.category === c).length
              return (
                <li key={c}>
                  <span className="chip">
                    <Icon name={c === 'security' ? 'lock' : c === 'scalability' ? 'scale' : 'eye'} />
                  </span>
                  <span className="grow"><strong>{c}</strong><span className="muted small">{plural(checked, 'rule')} checked</span></span>
                  <span className="figure">{found}<span className="muted small">{found === 1 ? 'finding' : 'findings'}</span></span>
                </li>
              )
            })}
          </ul>
          <p className="muted small">Indicators from static analysis, not proof of runtime behaviour. There is no pass or fail.</p>
        </Section>
      </div>

      <Section title="Migration roadmap" help="waves" actions={<a href="#/waves">Open wave plan →</a>}>
        <ol className="roadmap">
          {waves.map(w => (
            <li key={w}>
              <div className="step"><span>{w}</span></div>
              <strong>Wave {w}</strong>
              <div className="modules">
                {report.assessments.filter(a => a.wave === w).map(a => (
                  <span key={a.moduleId} className={`tag band-${a.risk.toLowerCase()}`} title={`Risk ${a.risk}`}>{a.module}</span>
                ))}
              </div>
            </li>
          ))}
        </ol>
        <p className="muted small">Dependency order only. The dot shows each module's risk band: green S, yellow M, orange L, red XL.</p>
      </Section>

      <Section title="Largest risks" help="waves">
        <DataTable
          rows={risks}
          columns={[
            { name: 'Module', value: a => a.module, render: a => <strong>{a.module}</strong> },
            {
              name: 'Risk score', value: a => a.riskScore, render: a => (
                <span className={`meter band-${a.risk.toLowerCase()}`}>
                  <span className="track"><span style={{ width: `${(Number(a.riskScore) || 0) * 100}%` }} /></span>
                  {a.riskScore}
                </span>
              ),
            },
            { name: 'Risk', value: a => a.riskScore, render: a => <Band band={a.risk} score={a.riskScore} /> },
            { name: 'Effort', value: a => a.effortScore, render: a => <Band band={a.effort} score={a.effortScore} /> },
            { name: 'Blocker findings', value: a => a.blockers },
            { name: 'Wave', value: a => a.wave },
          ]}
        />
      </Section>
    </>
  )
}

/** Shares of a whole. The legend carries every count, so colour is never the only cue. */
function Donut({ counts }: { counts: { name: string; count: number }[] }) {
  const total = counts.reduce((sum, c) => sum + c.count, 0)
  const R = 60, ROUND = 2 * Math.PI * R
  const shown = counts.filter(c => c.count > 0)
  let before = 0

  return (
    <div className="donut">
      <svg viewBox="0 0 160 160" role="img" aria-label={`${total} blocker findings by severity`}>
        <circle className="rest" cx="80" cy="80" r={R} />
        {shown.map(c => {
          const length = (c.count / total) * ROUND
          const start = before
          before += length
          return (
            <circle key={c.name} className={`segment sev-${c.name.toLowerCase()}`} cx="80" cy="80" r={R}
              strokeDasharray={`${Math.max(1, length - (shown.length > 1 ? 2 : 0))} ${ROUND}`}
              strokeDashoffset={-start} transform="rotate(-90 80 80)">
              <title>{`${c.name}: ${c.count}`}</title>
            </circle>
          )
        })}
        <text x="80" y="82" className="total">{total}</text>
        <text x="80" y="101" className="caption">findings</text>
      </svg>
      <ul>
        {counts.map(c => (
          <li key={c.name} className={`sev-${c.name.toLowerCase()}`}>
            <span className="swatch" />
            <span>{c.name}</span>
            <strong>{c.count}</strong>
          </li>
        ))}
      </ul>
    </div>
  )
}
