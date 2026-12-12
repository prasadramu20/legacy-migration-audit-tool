import { isValidElement, useEffect, useState, type ReactNode } from 'react'
import type { Rule } from '../api'
import { Severity, SEVERITIES } from './common'

// ---- small building blocks ------------------------------------------------------------------
const H = ({ children }: { children: ReactNode }) => <h3>{children}</h3>
const Btn = ({ children }: { children: ReactNode }) => <span className="kbd">{children}</span>
const Go = ({ to, children }: { to: string; children: ReactNode }) => <a href={`#/${to}`}>{children}</a>
const See = ({ id, children }: { id: string; children: ReactNode }) => <a href={`#/help/${id}`}>{children}</a>
const Tip = ({ children, warn }: { children: ReactNode; warn?: boolean }) => <div className={`tip${warn ? ' warn' : ''}`}>{children}</div>

const QA = ({ q, children }: { q: string; children: ReactNode }) => (
  <details>
    <summary>{q}</summary>
    <div>{children}</div>
  </details>
)

const Table = ({ head, rows }: { head: string[]; rows: ReactNode[][] }) => (
  <div className="scroll">
    <table>
      <thead><tr>{head.map(h => <th key={h}>{h}</th>)}</tr></thead>
      <tbody>{rows.map((r, i) => <tr key={i}>{r.map((c, j) => <td key={j}>{c}</td>)}</tr>)}</tbody>
    </table>
  </div>
)

interface Section { id: string; title: string; icon: string; keywords: string; body: ReactNode }

// ---- the help text ----------------------------------------------------------------------------
const SECTIONS: Section[] = [
  {
    id: 'about', title: 'What this tool does', icon: '💡', keywords: 'about overview purpose read only safe local .net',
    body: <>
      <p>This tool helps you plan the move of old <b>.NET Framework</b> applications (2.x onwards) to <b>.NET 10</b>. You point it at a folder of code. It tells you what is there, what will not move as it is, where exactly, and in what order to move.</p>
      <ul>
        <li><b>It never changes your code.</b> Nothing is edited, built, loaded or run. It gives advice only.</li>
        <li><b>It works on code that will not build.</b> It reads C# source, compiled assemblies and configuration files.</li>
        <li><b>Everything stays on your computer.</b> Nothing is sent anywhere, and there is no telemetry.</li>
        <li><b>Every finding has evidence:</b> a place in a file or assembly, and how sure the tool is.</li>
      </ul>
      <Tip warn>This is a static audit. It does not test load, speed, failover or security by attack, and it cannot confirm that a finished migration works.</Tip>
    </>,
  },
  {
    id: 'start', title: 'Your first audit', icon: '🚀', keywords: 'install start setup first time run audit folder browse key sample begin ui command',
    body: <>
      <ol>
        <li><b>Start the tool.</b> In the project folder, run <code>dotnet run --project src/Audit.Cli -- ui</code> and keep that terminal open.</li>
        <li><b>Open the address it prints</b>, all of it, including <code>?key=…</code>. The key lets this tab run audits. It changes each time you start the tool.</li>
        <li>Go to <Go to="new">New audit</Go>. Type the full path of the folder, or press <Btn>Browse</Btn> and pick it.</li>
        <li>Press <Btn>Run audit</Btn>. When it finishes, the result opens on the <Go to="overview">Overview</Go>.</li>
        <li>Open <Go to="coverage">Audit coverage</Go> first, to see what could not be analysed.</li>
      </ol>
      <Tip>To try it out, audit <code>samples/legacy-estate</code>, a small and deliberately bad application that comes with the project.</Tip>
      <H>What to put in the folder</H>
      <p>The source code, and any compiled DLLs and EXEs you have, for example copied from a server. Assemblies in <code>bin</code> folders are skipped unless you list them in <See id="settings">settings</See>.</p>
    </>,
  },
  {
    id: 'routine', title: 'How to work through an audit', icon: '🗓️', keywords: 'workflow routine process checklist plan steps order what next',
    body: <>
      <Table head={['Step', 'Where', 'What to decide']} rows={[
        ['1. Check what was read', <Go to="coverage">Audit coverage</Go>, 'Is anything important missing? Add the missing assemblies and audit again.'],
        ['2. Size the problem', <Go to="overview">Overview</Go>, 'How many blockers, in which modules, how severe.'],
        ['3. Go through blockers', <Go to="findings">Findings</Go>, 'For each: fix, replace, or keep on the old platform for now.'],
        ['4. Plan the order', <Go to="waves">Wave plan</Go>, 'Which modules move in the first wave. Start with low risk to learn.'],
        ['5. Note other risks', <Go to="findings">Findings</Go>, 'Set Family to NFR indicators: secrets, swallowed errors, shared state.'],
        ['6. Share it', <Go to="report">Report and export</Go>, 'Download or print the report for your team.'],
      ]} />
      <Tip>Audit again after a change. Each audit is kept, and you can switch between them with <b>Scan</b> at the top.</Tip>
    </>,
  },
  {
    id: 'waves', title: 'How waves, effort and risk work', icon: '📐', keywords: 'wave plan order effort risk score band s m l xl formula weights example dependency cycle',
    body: <>
      <H>1. Waves: the order to move in</H>
      <p>A module that depends on no other module is in <b>wave 1</b>. Every other module is one wave after the latest thing it needs. Within a wave, the lowest risk comes first. Modules that depend on each other (a cycle) share a wave.</p>
      <H>2. Effort and risk: relative sizes</H>
      <p>Each is a score from 0 to 1, shown as a band: <b>S</b> below 0.25, <b>M</b> below 0.5, <b>L</b> below 0.75, otherwise <b>XL</b>. They compare modules with each other. They are <b>not</b> estimates of time.</p>
      <Table head={['Input', 'Counts as 1.0 at', 'In effort', 'In risk']} rows={[
        ['Size', '50,000 lines', '35%', ''],
        ['Complexity (average per method)', '10', '25%', '20%'],
        ['Blockers (blocker 8, high 4, medium 2, low 1 points)', '40 points', '40%', '40%'],
        ['Coupling (modules used plus modules using)', '10', '', '25%'],
        ['Code not covered by tests', 'all of it', '', '15%'],
      ]} />
      <div className="example">
        <p><b>Example.</b> A module of 20,000 lines, average complexity 4, with two blocker and one high finding (20 points), linked to 3 modules, with no coverage report.</p>
        <ul>
          <li>Size = 20,000 / 50,000 = 0.40. Complexity = (4 − 1) / 9 = 0.33. Blockers = 20 / 40 = 0.50. Coupling = 3 / 10 = 0.30.</li>
          <li>Effort = 0.35 × 0.40 + 0.25 × 0.33 + 0.40 × 0.50 = <b>0.42, band M</b>.</li>
          <li>Risk: coverage is unknown, so it is left out and the rest scaled up: (0.40 × 0.50 + 0.25 × 0.30 + 0.20 × 0.33) / 0.85 = <b>0.40, band M</b>.</li>
        </ul>
      </div>
      <p>These are the default weights, not yet calibrated on real estates. You can change them in <See id="settings">settings</See>; the weights used are printed under the wave plan. NFR findings change no band and no wave.</p>
      <Tip warn>Waves express dependency order only. Some migrations also need multi-targeting or a strangler facade.</Tip>
    </>,
  },
  {
    id: 'confidence', title: 'Evidence and confidence', icon: '🔎', keywords: 'evidence confidence source binary inferred pdb reference assemblies heuristic fingerprint',
    body: <>
      <Table head={['Confidence', 'Meaning', 'What to do']} rows={[
        [<b>source</b>, 'Resolved from source code.', 'Trust the location.'],
        [<b>binary</b>, 'Read from a compiled assembly. Gives a type and method; a file and line only if a PDB was present.', 'Check the assembly matches the source you will migrate.'],
        [<b>inferred</b>, 'Matched by name, because a reference could not be resolved.', 'Check these by hand first.'],
      ]} />
      <p>You get fewer inferred findings when the .NET Framework reference assemblies for each project's version are in the NuGet cache or installed as targeting packs.</p>
      <p>Rules about code patterns, such as empty catch blocks or SQL built from strings, are heuristics. They can miss cases and can be wrong.</p>
    </>,
  },
  {
    id: 'scans', title: 'Screen guide: New audit and scans', icon: '➕', keywords: 'new audit run browse folder scan list history switch navigate sort',
    body: <>
      <ul>
        <li><Go to="new">New audit</Go> runs an audit of a folder. One runs at a time, and you can use other screens meanwhile. If you left the screen, reload the page to see the result.</li>
        <li>The <b>Scan</b> list at the top picks which audit every screen and download shows, latest first.</li>
        <li>The <b>?</b> beside a heading opens the help for it.</li>
        <li>Press a column heading to sort a table; press again to reverse.</li>
        <li>The colours follow your system's light or dark setting.</li>
      </ul>
    </>,
  },
  {
    id: 'overview', title: 'Screen guide: Overview', icon: '🏠', keywords: 'overview dashboard summary severity roadmap largest risks lines',
    body: <>
      <p>The <Go to="overview">Overview</Go> answers "how big is the problem?" in one look.</p>
      <ul>
        <li>The cards count modules, lines of code, blockers, NFR indicators, waves and diagnostics.</li>
        <li><b>Blockers by severity</b>: how many are of each level.</li>
        <li><b>NFR readiness</b>: rules checked and findings in each category.</li>
        <li><b>Migration roadmap</b>: which modules are in which wave.</li>
        <li><b>Largest risks</b>: the five modules with the highest risk score.</li>
      </ul>
      <Tip>"Unknown" means the tool could not tell, for example the lines of a module read only from its DLL. It is never shown as zero.</Tip>
    </>,
  },
  {
    id: 'findings', title: 'Screen guide: Findings', icon: '🛡️', keywords: 'findings search filter family severity category blocker high medium low details remediation',
    body: <>
      <p><Go to="findings">Findings</Go> lists one row for each rule matched on a piece of code or configuration.</p>
      <ul>
        <li>Use <b>Search</b> for a rule, title, type or file name.</li>
        <li><b>Family</b> separates migration blockers from NFR indicators. <b>Severity</b> and <b>Category</b> narrow it further.</li>
        <li>Press a row for what matched, how to fix it and every place it occurs. Press <Btn>Close</Btn> or Escape to return.</li>
      </ul>
      <H>Severity</H>
      <Table head={['Level', 'Meaning']} rows={[
        [<Severity value="Blocker" />, 'The code cannot move as it is.'],
        [<><Severity value="High" /> <Severity value="Medium" /> <Severity value="Low" /></>, 'Decreasing weight. The rule sets the severity.'],
      ]} />
      <p>Each finding has a <b>fingerprint</b> that stays the same between audits, even when line numbers move. Renaming or moving the code gives a new one.</p>
    </>,
  },
  {
    id: 'inventory', title: 'Screen guide: Inventory', icon: '📦', keywords: 'inventory modules packages data stores endpoints framework nuget connection',
    body: <>
      <p><Go to="inventory">Inventory</Go> is the list of what you have.</p>
      <ul>
        <li><b>Modules</b>: projects and assemblies, their framework version, lines, and whether read from source, binary or both.</li>
        <li><b>Packages</b>: those listed in project files and <code>packages.config</code>. Check each has a .NET 10 version.</li>
        <li><b>Referenced libraries</b>: DLLs the audit lists and does not look into, because they are third-party or were not in the folder.</li>
        <li><b>Data stores</b>: connection names, providers and database names. Passwords, server names and user names are never stored.</li>
        <li><b>Endpoints and markup</b>: Web Forms pages, controls and web services.</li>
      </ul>
    </>,
  },
  {
    id: 'dependencies', title: 'Screen guide: Dependencies', icon: '🔗', keywords: 'dependencies diagram arrows cycle trace used by depends on',
    body: <>
      <p><Go to="dependencies">Dependencies</Go> draws the modules in one column per wave. An arrow points from a module to what it needs. A box's colour is its risk band.</p>
      <ul>
        <li>Press a box (or Tab to it and press Enter) to fade everything unrelated and list what it needs and what uses it. Press <Btn>Clear selection</Btn> to go back.</li>
        <li><b>Cycles</b> must move together, or be broken first.</li>
      </ul>
      <Tip warn>Only dependencies that could be read are shown. Reflection, configuration-driven loading and dependency injection can hide others. No diagram is drawn for more than 150 modules.</Tip>
    </>,
  },
  {
    id: 'nfr', title: 'NFR readiness', icon: '🧭', keywords: 'nfr non-functional security scalability observability availability performance secret pass fail',
    body: <>
      <p>NFR means non-functional requirements: how well a system behaves, rather than what it does. NFR rules look for warning signs of poor <b>scalability</b>, <b>observability</b> and <b>security</b>. They come in an add-on pack; without one, NFR readiness is shown as not assessed.</p>
      <ul>
        <li>They are signs to look into, not proof. There is deliberately no pass or fail score.</li>
        <li>A category that no installed pack has rules for is listed as not assessed, under <Go to="coverage">Audit coverage</Go>.</li>
        <li>A password found in code is reported by place only. Its value is never recorded.</li>
      </ul>
    </>,
  },
  {
    id: 'coverage', title: 'Screen guide: Audit coverage', icon: '🔍', keywords: 'coverage diagnostics not assessed not analysed partly missing',
    body: <>
      <p><Go to="coverage">Audit coverage</Go> says what the audit could and could not see.</p>
      <ul>
        <li><b>Findings by confidence</b>: each counted once, under its strongest evidence.</li>
        <li><b>Not assessed</b>: what could not be concluded.</li>
        <li><b>Not analysed or partly analysed</b>: each skipped project, file or assembly, and why.</li>
      </ul>
      <Tip warn>A short list of findings is only good news if little is listed here.</Tip>
    </>,
  },
  {
    id: 'export', title: 'Download the report', icon: '📄', keywords: 'download export report pdf word docx doc markdown md html sarif',
    body: <>
      <p>Open <Go to="report">Report and export</Go> and press a format. The file covers the whole selected audit; filters on Findings do not change it.</p>
      <Table head={['Format', 'Use it for']} rows={[
        [<Btn>Markdown</Btn>, 'A wiki or repository. Includes the diagram as Mermaid.'],
        [<Btn>SARIF</Btn>, 'Findings only, for code scanning tools. Some do not show findings from binaries.'],
      ]} />
      <p>Add-on packs can offer more formats. They appear on the same page.</p>
    </>,
  },
  {
    id: 'print', title: 'Print the report', icon: '🖨️', keywords: 'print printer paper preview save as pdf',
    body: <>
      <ol>
        <li>Open <Go to="report">Report and export</Go>.</li>
        <li>Wait for the preview, then press <Btn>Print report</Btn>. The preview needs an add-on pack that writes HTML.</li>
        <li>In the print window, pick a printer or Save as PDF.</li>
      </ol>
      <Tip>Use that button. The browser's own print command prints the screen, not the full report.</Tip>
    </>,
  },
  {
    id: 'settings', title: 'Settings (audit.yml)', icon: '⚙️', keywords: 'settings configuration audit.yml exclude binaries coverage cobertura rule packs scoring weights',
    body: <>
      <p>Optional. Put a file called <code>audit.yml</code> at the top of the folder you audit. It applies to the next audit.</p>
      <pre>{`exclude: ["**/Generated/**"]
binaries: ["lib/**/*.dll", "**/bin/Release/*.dll"]
coverage: ["coverage/cobertura.xml"]
rulePacks: ["rules/our-company"]
scoring:
  thresholds: { loc: 50000, complexity: 10, blockerPoints: 40, coupling: 10 }`}</pre>
      <Table head={['Entry', 'What it does']} rows={[
        [<code>exclude</code>, 'Files and folders to leave out.'],
        [<code>binaries</code>, 'Assemblies to read even from bin, obj or packages, which are skipped otherwise.'],
        [<code>firstParty</code>, 'DLLs that are your own code, when the audit took them for third-party libraries.'],
        [<code>thirdParty</code>, 'DLLs to list as libraries and not audit.'],
        [<code>coverage</code>, 'Test coverage reports in Cobertura format. File names, not patterns.'],
        [<code>rulePacks</code>, 'Folders with your own rules.'],
        [<code>scoring</code>, 'Weights, limits and band edges for effort and risk.'],
      ]} />
      <Tip>An <code>audit.yml</code> found inside the audited folder is not trusted: it may only name files inside that folder. To use others, run from the <See id="cli">command line</See> with <code>--config</code>.</Tip>
    </>,
  },
  {
    id: 'packs', title: 'Write your own rules', icon: '🧩', keywords: 'rules pack custom yaml own company usesApi',
    body: <>
      <p>A rule pack is a folder with <code>pack.yml</code> (its <code>id</code> and <code>version</code>) and one file per rule. Packs are data only and cannot run code.</p>
      <pre>{`id: ACME-001
family: blocker
title: Internal message bus
severity: high
match: { usesApi: [Acme.Legacy.Bus] }`}</pre>
      <ol>
        <li>Make the folder inside the audited folder, for example <code>rules/our-company</code>.</li>
        <li>List it under <code>rulePacks</code> in <code>audit.yml</code>.</li>
        <li>Run the audit again.</li>
      </ol>
      <p>Using a rule ID twice is an error. The report names the packs and versions used.</p>
    </>,
  },
  {
    id: 'cli', title: 'From the command line', icon: '⌨️', keywords: 'command line cli scan analyze report run exit code db port config',
    body: <>
      <Table head={['Command', 'What it does']} rows={[
        [<code>run &lt;folder&gt;</code>, 'Audits a folder and writes the report files to audit-report.'],
        [<code>ui</code>, 'Opens this interface. Takes --db and --port.'],
        [<code>scan &lt;folder&gt;</code>, 'Reads the code only.'],
        [<code>analyze</code>, 'Matches rules and plans waves again, for example after changing rules.'],
        [<code>report --format md</code>, 'Writes one format: md, sarif, one an add-on supplies, or all.'],
      ]} />
      <p>Put <code>dotnet run --project src/Audit.Cli --</code> before each. Exit codes: 0 complete, 2 partial, 1 failed.</p>
    </>,
  },
  {
    id: 'privacy', title: 'Privacy and security', icon: '🔒', keywords: 'privacy security confidential key password local sign in network',
    body: <>
      <ul>
        <li>Your code does not leave this computer, and this page is served to this computer only.</li>
        <li>Running audits and browsing folders need the key in the printed address. Do not share it.</li>
        <li>There is no sign-in: another user of this computer could read results while the tool runs. Stop it (Ctrl+C) when done.</li>
        <li>The database and reports describe internal systems. Treat them as confidential.</li>
      </ul>
    </>,
  },
  {
    id: 'troubleshooting', title: 'Problems and questions', icon: '🛟', keywords: 'faq troubleshooting error not working failed missing blocked port font',
    body: <>
      <QA q="It says audits cannot be started from this tab."><p>Open the address the <code>ui</code> command printed, including its <code>?key=</code> part.</p></QA>
      <QA q="It says it could not load, or Failed to fetch."><p>The tool has stopped. Start it again and open the new address.</p></QA>
      <QA q="My earlier audits are not listed."><p>The tool reads <code>audit.db</code> in the folder you started it from. Start it there, or pass the file with <code>--db</code>.</p></QA>
      <QA q="The port is already in use."><p>Start with another, such as <code>--port 5200</code>.</p></QA>
      <QA q="A project is missing."><p>Check <Go to="coverage">Audit coverage</Go>. Only C# is read from source; VB.NET is read from compiled assemblies only.</p></QA>
      <QA q="Many findings say inferred."><p>Reference assemblies are missing. See <See id="confidence">Evidence and confidence</See>.</p></QA>
      <QA q="There are no findings. Is the code clean?"><p>Not necessarily. Only the listed rules were checked, and anything under <Go to="coverage">Audit coverage</Go> was not.</p></QA>
      <QA q="It says the scan has not been analyzed."><p>Its audit stopped part way. Run the audit again, or run <code>analyze</code> from the command line.</p></QA>
      <QA q="It says the web interface has not been built."><p>In the <code>ui</code> folder run <code>npm install</code> and <code>npm run build</code>, then start again.</p></QA>
          </>,
  },
  {
    id: 'glossary', title: 'Words used in the app', icon: '📖', keywords: 'glossary terms definitions meaning',
    body: <Table head={['Word', 'Meaning']} rows={[
      ['Estate', 'All the applications and code in the audited folder.'],
      ['Module', 'A part that is built or deployed on its own: a project or assembly.'],
      ['Migration blocker', 'Something that does not work, or is not supported, on the new platform.'],
      ['NFR', 'Non-functional requirement, such as security or scalability.'],
      ['Wave', 'Modules that can move once the earlier waves have moved.'],
      ['Cycle', 'Modules that depend on each other, directly or through others.'],
      ['Complexity', 'The number of paths through a method. Higher is harder to change safely.'],
      ['Strangler facade', 'A front that sends each request to the old or new system, so parts move one at a time.'],
      ['Diagnostic', 'A note that something was skipped or only partly analysed.'],
    ]} />,
  },
]

/** The words of a topic, for searching. */
function textOf(node: ReactNode): string {
  if (typeof node === 'string' || typeof node === 'number') return `${node}`
  if (Array.isArray(node)) return node.map(textOf).join('')
  if (!isValidElement<{ children?: ReactNode; q?: string; rows?: ReactNode[][] }>(node)) return ''
  const { children, q, rows } = node.props
  return ` ${q ?? ''} ${textOf(children)}${textOf(rows)} `
}

const SEARCHABLE = SECTIONS.map(s => ({ section: s, text: `${s.title} ${s.keywords} ${textOf(s.body)}`.toLowerCase() }))

function RuleReference({ rules }: { rules?: Rule[] }) {
  if (!rules) return <p>Run an audit to see the rules it was checked against.</p>
  const sorted = [...rules].sort((a, b) => SEVERITIES.indexOf(a.severity) - SEVERITIES.indexOf(b.severity) || a.id.localeCompare(b.id))
  return (
    <>
      <p>The {rules.length} rules the selected audit was checked against. Press one for how to fix it.</p>
      {sorted.map(r => (
        <details key={r.id}>
          <summary><Severity value={r.severity} /> <b>{r.id}</b> {r.title}</summary>
          <div>
            <p>{r.family === 'nfr' ? 'NFR indicator' : 'Migration blocker'} · {r.category}</p>
            <p>{r.remediation}</p>
          </div>
        </details>
      ))}
    </>
  )
}

export function Help({ topic, rules }: { topic: string; rules?: Rule[] }) {
  const [search, setSearch] = useState('')
  const words = search.toLowerCase().split(/\s+/).filter(Boolean)
  const reference: Section = { id: 'rules', title: 'Rule reference', icon: '📚', keywords: '', body: <RuleReference rules={rules} /> }
  const ruleText = (rules ?? []).map(r => `${r.id} ${r.title} ${r.category} ${r.remediation}`).join(' ')

  const all = [...SEARCHABLE, { section: reference, text: `rule reference ${ruleText}`.toLowerCase() }]
  // The glossary reads best last.
  all.push(...all.splice(all.findIndex(s => s.section.id === 'glossary'), 1))
  const shown = all.filter(s => words.every(w => s.text.includes(w))).map(s => s.section)

  const scrollTo = (id: string) => document.getElementById(`help-${id}`)?.scrollIntoView()
  useEffect(() => { if (topic) scrollTo(topic) }, [topic])

  return (
    <>
      <p className="lead">Everything you need to use the tool, in plain words. New here? Start with the first two sections.</p>
      <div className="help">
        <aside>
          <input type="search" aria-label="Search help" placeholder="Search help…" value={search} onChange={e => setSearch(e.target.value)} />
          <nav aria-label="Help contents">
            {shown.map(s => (
              <a key={s.id} href={`#/help/${s.id}`} aria-current={s.id === topic ? 'true' : undefined} onClick={() => scrollTo(s.id)}>
                <span aria-hidden="true">{s.icon}</span>{s.title}
              </a>
            ))}
          </nav>
        </aside>
        <div className="sections">
          {shown.length === 0 && <div className="notice">Nothing matches "{search}". Try a simpler word, such as "wave", "print" or "key".</div>}
          {shown.map(s => (
            <section key={s.id} id={`help-${s.id}`} className="card">
              <h2><span aria-hidden="true">{s.icon}</span>{s.title}</h2>
              {s.body}
              <div className="top">
                <button type="button" className="link" onClick={() => window.scrollTo({ top: 0, behavior: 'smooth' })}>Back to top</button>
              </div>
            </section>
          ))}
        </div>
      </div>
    </>
  )
}
