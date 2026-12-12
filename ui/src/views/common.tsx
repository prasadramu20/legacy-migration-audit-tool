import { useMemo, useState, type ReactNode } from 'react'

export const SEVERITIES = ['Blocker', 'High', 'Medium', 'Low']

export const Severity = ({ value }: { value: string }) => <span className={`tag sev-${value.toLowerCase()}`}>{value}</span>

export const Band = ({ band, score }: { band: string; score: string }) =>
  <span className={`tag band-${band.toLowerCase()}`} title={`Score ${score}`}>{band}</span>

export const Section = ({ title, help, actions, children }: { title: string; help?: string; actions?: ReactNode; children: ReactNode }) => (
  <section className="card">
    <header>
      <h2>{title}</h2>
      {help && <a className="helplink" href={`#/help/${help}`} aria-label={`Help: ${title}`} title="Help">?</a>}
      <div className="actions">{actions}</div>
    </header>
    {children}
  </section>
)

export interface Column<T> {
  name: string
  /** What is sorted and searched, and what is shown unless render is given. */
  value: (row: T) => string | number
  render?: (row: T) => ReactNode
}

/** A table that sorts by any column. Numbers held as text sort as numbers. */
export function DataTable<T>({ columns, rows, empty = 'Nothing to show.', onSelect }: {
  columns: Column<T>[]; rows: T[]; empty?: string; onSelect?: (row: T) => void
}) {
  const [sort, setSort] = useState<{ column: number; down: boolean }>()
  const sorted = useMemo(() => {
    if (!sort) return rows
    const value = columns[sort.column].value
    const compare = (a: T, b: T) => String(value(a)).localeCompare(String(value(b)), undefined, { numeric: true })
    return [...rows].sort((a, b) => sort.down ? compare(b, a) : compare(a, b))
  }, [rows, sort, columns])

  if (rows.length === 0) return <p className="muted">{empty}</p>

  return (
    <div className="scroll">
      <table>
        <thead>
          <tr>
            {columns.map((c, i) => (
              <th key={c.name} aria-sort={sort?.column === i ? (sort.down ? 'descending' : 'ascending') : undefined}>
                <button type="button" onClick={() => setSort({ column: i, down: sort?.column === i && !sort.down })}>
                  {c.name}{sort?.column === i && (sort.down ? ' ↓' : ' ↑')}
                </button>
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {sorted.map((row, r) => (
            <tr key={r} className={onSelect ? 'clickable' : undefined} onClick={onSelect && (() => onSelect(row))}>
              {columns.map((c, i) => {
                const content = c.render ? c.render(row) : c.value(row)
                // The first cell holds a button, so that a row can be opened from the keyboard.
                return <td key={c.name}>{onSelect && i === 0 ? <button type="button" className="link">{content}</button> : content}</td>
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
