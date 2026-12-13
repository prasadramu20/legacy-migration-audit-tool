import { useEffect, useState } from 'react'

// The shapes of ReportDto in src/Audit.Web/WebHost.cs.

export interface Scan { id: string; root: string; startedUtc: string; toolVersion: string }
export interface Rule { id: string; family: string; category: string; severity: string; title: string; remediation: string }
export interface Module { id: string; name: string; targetFramework: string; loc: string; readFrom: string }
export interface Assessment {
  moduleId: string; module: string; wave: number; cycle: number
  effort: string; effortScore: string; risk: string; riskScore: string
  blockers: string; complexity: string; fanIn: string; fanOut: string; coverage: string; unknown: string
}
export interface Evidence { file: string; line: number; column: number; confidence: 'Source' | 'Binary' | 'Inferred'; member: string | null }
export interface Finding {
  family: string; category: string; severity: string; ruleId: string; title: string; affected: string
  matched: string; remediation: string; fingerprint: string; evidence: Evidence[]; module: string
}
export interface Report {
  scan: Scan
  rulePacks: string
  rules: Rule[]
  modules: Module[]
  typeCount: number
  methodCount: number
  dependencies: { from: string; to: string }[]
  assessments: Assessment[]
  scoring: string
  coverageNotes: string[]
  dataStores: { name: string; provider: string; database: string }[]
  endpoints: { route: string; protocol: string }[]
  packages: { name: string; version: string; source: string; usedBy: string }[]
  libraries: { name: string; version: string; targetFramework: string; source: string; usedBy: string }[]
  findings: Finding[]
  notAssessed: string[]
  diagnostics: { level: string; unit: string; message: string }[]
  added: Block[]
  seams: Block[]
}

/** A piece of a section an add-on wrote. */
export interface Block {
  kind: 'heading' | 'paragraph' | 'table' | 'bullets'
  level: number
  text: string | null
  headers: string[] | null
  rows: string[][] | null
  items: string[] | null
}

export interface AuditStatus { state: 'idle' | 'running' | 'done' | 'failed'; root: string | null; scanId: string | null; partial: boolean; error: string | null }
export interface FolderList { path: string; parent: string | null; folders: string[] }

// The key arrives in the address that the ui command prints. It is kept for this tab, and taken out of the address bar.
const given = new URLSearchParams(window.location.search).get('key')
if (given) {
  sessionStorage.setItem('audit-key', given)
  window.history.replaceState(null, '', window.location.pathname + window.location.hash)
}

export const hasKey = () => sessionStorage.getItem('audit-key') !== null

const keyHeader = (): Record<string, string> => ({ 'X-Audit-Key': sessionStorage.getItem('audit-key') ?? '' })

export async function startAudit(root: string) {
  const response = await fetch('/api/audits', {
    method: 'POST', headers: { ...keyHeader(), 'Content-Type': 'application/json' }, body: JSON.stringify({ root }),
  })
  return await answer<AuditStatus>(response)
}

export async function getJson<T>(url: string, signal: AbortSignal): Promise<T> {
  return await answer<T>(await fetch(url, { signal, headers: keyHeader() }))
}

async function answer<T>(response: Response): Promise<T> {
  if (!response.ok) {
    // The server explains a refusal, such as a scan that was never analyzed.
    const problem = await response.json().catch(() => null) as { detail?: string } | null
    throw new Error(problem?.detail ?? `The server answered ${response.status}.`)
  }
  return await response.json() as T
}

export interface Format { id: string; name: string; use: string; preview: boolean }

/** The report formats installed, which depend on the add-on packs. */
export function useFormats() {
  const [formats, setFormats] = useState<Format[]>([])
  useEffect(() => {
    fetch('/api/formats').then(r => r.ok ? r.json() : []).then(setFormats, () => setFormats([]))
  }, [])
  return formats
}

export const reportUrl = (scan: string, format: string, inline = false) =>
  `/api/scans/${encodeURIComponent(scan)}/report.${format}${inline ? '?inline=true' : ''}`
