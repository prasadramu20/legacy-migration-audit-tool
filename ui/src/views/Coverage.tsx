import type { Report } from '../api'
import { DataTable, Section } from './common'

export function Coverage({ report }: { report: Report }) {
  // A finding counts once, under the strongest evidence it has.
  const order = ['Source', 'Binary', 'Inferred']
  const strongest = report.findings.map(f => order.find(c => f.evidence.some(e => e.confidence === c)))

  return (
    <>
      <p className="notice">Read this before treating a short list of findings as good news. What was not analysed was not checked.</p>
      <div className="columns">
        <Section title="Findings by confidence" help="confidence">
          <DataTable rows={order} columns={[
            { name: 'Strongest evidence', value: c => c.toLowerCase() },
            { name: 'Findings', value: c => strongest.filter(s => s === c).length },
          ]} />
          {report.coverageNotes.length > 0 && <ul>{report.coverageNotes.map(n => <li key={n}>{n}</li>)}</ul>}
        </Section>
        <Section title="Not assessed" help="nfr">
          <ul>{report.notAssessed.map(n => <li key={n}>{n}</li>)}</ul>
        </Section>
      </div>
      <Section title={`Not analysed or partly analysed (${report.diagnostics.length})`} help="troubleshooting">
        <DataTable rows={report.diagnostics} empty="The adapter reported no problem." columns={[
          { name: 'Level', value: d => d.level },
          { name: 'Unit', value: d => d.unit },
          { name: 'Message', value: d => d.message },
        ]} />
      </Section>
      <p className="muted small">Rule packs: {report.rulePacks} ({report.rules.length} rules). Scanned with version {report.scan.toolVersion}.</p>
    </>
  )
}
