import type { Report } from '../api'
import { Added } from './Added'
import { DataTable, Section } from './common'

export function Inventory({ report }: { report: Report }) {
  return (
    <>
      <Section title={`Modules (${report.modules.length})`} help="inventory">
        <p className="muted">{report.typeCount.toLocaleString()} types and {report.methodCount.toLocaleString()} methods.</p>
        <DataTable rows={report.modules} columns={[
          { name: 'Module', value: m => m.name },
          { name: 'Target framework', value: m => m.targetFramework },
          { name: 'Lines', value: m => m.loc },
          { name: 'Read from', value: m => m.readFrom },
        ]} />
      </Section>
      <Section title={`Packages (${report.packages.length})`} help="inventory">
        <DataTable rows={report.packages} columns={[
          { name: 'Package', value: p => p.name },
          { name: 'Version', value: p => p.version },
          { name: 'Listed in', value: p => p.source },
          { name: 'Used by', value: p => p.usedBy },
        ]} />
      </Section>
      <Section title={`Referenced libraries (${report.libraries.length})`} help="inventory">
        <p className="muted">DLLs the estate refers to and the audit did not look into. Check that each has a version for modern .NET.</p>
        <DataTable rows={report.libraries} columns={[
          { name: 'Library', value: l => l.name },
          { name: 'Version', value: l => l.version },
          { name: 'Built for', value: l => l.targetFramework },
          { name: 'Found', value: l => l.source },
          { name: 'Used by', value: l => l.usedBy },
        ]} />
      </Section>
      <Section title={`Data stores (${report.dataStores.length})`} help="inventory">
        <DataTable rows={report.dataStores} columns={[
          { name: 'Name', value: d => d.name },
          { name: 'Provider', value: d => d.provider },
          { name: 'Database', value: d => d.database },
        ]} />
      </Section>
      <Section title={`Endpoints and markup (${report.endpoints.length})`} help="inventory">
        <DataTable rows={report.endpoints} columns={[
          { name: 'File', value: e => e.route },
          { name: 'Kind', value: e => e.protocol },
        ]} />
      </Section>
      <Added blocks={report.added} />
    </>
  )
}
