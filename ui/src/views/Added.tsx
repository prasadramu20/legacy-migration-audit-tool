import type { Block } from '../api'
import { DataTable, Section } from './common'

/** Sections sent as blocks, such as those an add-on wrote. Each level 2 heading starts a card. */
export function Added({ blocks }: { blocks: Block[] }) {
  const cards: { title: string; blocks: Block[] }[] = []
  for (const block of blocks) {
    if (block.kind === 'heading' && block.level <= 2) cards.push({ title: block.text ?? '', blocks: [] })
    else {
      if (cards.length === 0) cards.push({ title: 'Added', blocks: [] })
      cards[cards.length - 1].blocks.push(block)
    }
  }

  return cards.map((card, c) => (
    <Section key={c} title={card.title}>
      {card.blocks.map((block, b) =>
        block.kind === 'heading' ? <h3 key={b}>{block.text}</h3>
        : block.kind === 'table' ? (
          <DataTable key={b} rows={block.rows ?? []}
            columns={(block.headers ?? []).map((name, i) => ({
              name, value: (row: string[]) => row[i], render: (row: string[]) => <span style={{ whiteSpace: 'pre-line' }}>{row[i]}</span>,
            }))} />
        )
        : block.kind === 'bullets' ? <ul key={b}>{block.items?.map((item, i) => <li key={i}>{item}</li>)}</ul>
        : block.level === 1 ? <p key={b}><strong>{block.text}</strong></p>
        : <p key={b} className="muted">{block.text}</p>)}
    </Section>
  ))
}
