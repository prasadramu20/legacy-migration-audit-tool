import type { Report } from '../api'
import { Band, DataTable, Section } from './common'

export function WavePlan({ report }: { report: Report }) {
  const lines = new Map(report.modules.map(m => [m.id, m.loc]))
  const waves = [...new Set(report.assessments.map(a => a.wave))].sort((a, b) => a - b)

  return (
    <>
      <p className="notice">
        Waves express dependency order only: a module comes after what it depends on. Moving in this order may still need
        multi-targeting or a strangler facade. Effort and risk bands are relative, not estimates of time.
      </p>
      {waves.map(wave => {
        const modules = report.assessments.filter(a => a.wave === wave)
        return (
          <Section key={wave} title={`Wave ${wave} · ${modules.length} ${modules.length === 1 ? 'module' : 'modules'}`} help="waves">
            <DataTable rows={modules} columns={[
              { name: 'Module', value: a => a.module, render: a => <>{a.module} {a.cycle > 0 && <span className="tag">in a cycle</span>}</> },
              { name: 'Effort', value: a => a.effortScore, render: a => <Band band={a.effort} score={a.effortScore} /> },
              { name: 'Risk', value: a => a.riskScore, render: a => <Band band={a.risk} score={a.riskScore} /> },
              { name: 'Blockers', value: a => a.blockers },
              { name: 'Lines', value: a => lines.get(a.moduleId) ?? 'unknown' },
              { name: 'Avg. complexity', value: a => a.complexity },
              { name: 'Used by', value: a => a.fanIn },
              { name: 'Uses', value: a => a.fanOut },
              { name: 'Coverage', value: a => a.coverage },
              { name: 'Unknown inputs', value: a => a.unknown },
            ]} />
          </Section>
        )
      })}
      <p className="muted small">{report.scoring}</p>
      <p className="muted small">NFR findings change no band and no wave.</p>
    </>
  )
}
