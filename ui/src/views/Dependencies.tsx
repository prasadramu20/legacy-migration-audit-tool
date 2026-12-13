import { useEffect, useState } from 'react'
import type { Report } from '../api'
import { Added } from './Added'
import { Section } from './common'

const WIDTH = 200, HEIGHT = 32, COLUMN = 280, ROW = 48, TOP = 28, LIMIT = 150

export function Dependencies({ report }: { report: Report }) {
  const [selected, setSelected] = useState<string>()
  useEffect(() => setSelected(undefined), [report])

  const names = new Map(report.assessments.map(a => [a.moduleId, a.module]))
  const uses = report.dependencies.filter(d => d.from === selected).map(d => names.get(d.to)!).sort()
  const usedBy = report.dependencies.filter(d => d.to === selected).map(d => names.get(d.from)!).sort()
  const cycles = [...new Set(report.assessments.filter(a => a.cycle > 0).map(a => a.cycle))]
    .map(c => report.assessments.filter(a => a.cycle === c).map(a => a.module).sort())

  // One column per wave, so every arrow outside a cycle points left, to what is needed first.
  const rows = new Map<number, number>()
  const connected = new Set(report.dependencies.flatMap(d => [d.from, d.to]))
  const drawn = report.assessments.filter(a => connected.has(a.moduleId))
  const alone = report.assessments.length - drawn.length
  const at = new Map(drawn.map(a => {
    const row = rows.get(a.wave) ?? 0
    rows.set(a.wave, row + 1)
    return [a.moduleId, { x: (a.wave - 1) * COLUMN, y: TOP + row * ROW }]
  }))
  const width = Math.max(0, ...[...at.values()].map(p => p.x)) + WIDTH + 50
  const height = Math.max(0, ...[...at.values()].map(p => p.y)) + HEIGHT + 4

  const path = (from: string, to: string) => {
    const a = at.get(from)!, b = at.get(to)!
    const y1 = a.y + HEIGHT / 2, y2 = b.y + HEIGHT / 2
    // Within a wave there is only a cycle, drawn as a bow on the right.
    return a.x === b.x
      ? `M${a.x + WIDTH},${y1}C${a.x + WIDTH + 45},${y1} ${b.x + WIDTH + 45},${y2} ${b.x + WIDTH},${y2}`
      : `M${a.x},${y1}C${a.x - 40},${y1} ${b.x + WIDTH + 40},${y2} ${b.x + WIDTH},${y2}`
  }
  const linked = (id: string) => !selected || id === selected ||
    report.dependencies.some(d => (d.from === selected && d.to === id) || (d.to === selected && d.from === id))
  const toggle = (id: string) => setSelected(selected === id ? undefined : id)

  return (
    <>
      <Section title="Module dependencies by wave" help="dependencies"
        actions={selected && <button type="button" onClick={() => setSelected(undefined)}>Clear selection</button>}>
        {drawn.length > LIMIT
          ? <p className="muted">No diagram: it would not be readable with more than {LIMIT} modules. Use the wave plan instead.</p>
          : (
            <div className="scroll">
              <svg className="graph" width={width} height={height} viewBox={`-1 -1 ${width} ${height}`} role="group" aria-label="Module dependency diagram">
                <defs>
                  <marker id="arrow" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="7" markerHeight="7" orient="auto">
                    <path d="M0,0L8,4L0,8z" />
                  </marker>
                </defs>
                {[...rows.keys()].map(w => <text key={w} className="wave" x={(w - 1) * COLUMN} y={14}>Wave {w}</text>)}
                {report.dependencies.map((d, i) => (
                  <path key={i} className={`link ${selected && d.from !== selected && d.to !== selected ? 'dim' : ''}`}
                    d={path(d.from, d.to)} markerEnd="url(#arrow)" />
                ))}
                {drawn.map(a => {
                  const p = at.get(a.moduleId)!
                  return (
                    <g key={a.moduleId} className={`node band-${a.risk.toLowerCase()} ${linked(a.moduleId) ? '' : 'dim'} ${selected === a.moduleId ? 'selected' : ''}`}
                      role="button" tabIndex={0} aria-pressed={selected === a.moduleId} onClick={() => toggle(a.moduleId)}
                      onKeyDown={e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); toggle(a.moduleId) } }}>
                      <title>{a.module}, risk {a.risk}</title>
                      <rect x={p.x} y={p.y} width={WIDTH} height={HEIGHT} rx={6} />
                      <text x={p.x + 10} y={p.y + 21}>{a.module.length > 28 ? `${a.module.slice(0, 27)}…` : a.module}</text>
                    </g>
                  )
                })}
              </svg>
            </div>
          )}
        {alone > 0 && <p className="muted small">Modules with no dependency on or from another module, left out of the diagram: {alone}.</p>}
        {selected ? (
          <div className="columns">
            <div><h3>{names.get(selected)} depends on</h3><p>{uses.join(', ') || 'No module that was read.'}</p></div>
            <div><h3>Used by</h3><p>{usedBy.join(', ') || 'No module that was read.'}</p></div>
          </div>
        ) : <p className="muted small">Select a module to trace what it depends on and what uses it. An arrow points to what is needed first.</p>}
      </Section>

      <Section title={`Cycles (${cycles.length})`} help="dependencies">
        {cycles.length === 0
          ? <p className="muted">No cycle was found among the module dependencies that were read.</p>
          : <><p>The modules of a cycle must move together, or the cycle must be untangled first.</p>
              <ul>{cycles.map(c => <li key={c.join()}>{c.join(', ')}</li>)}</ul></>}
      </Section>

      <Added blocks={report.seams} />
    </>
  )
}
