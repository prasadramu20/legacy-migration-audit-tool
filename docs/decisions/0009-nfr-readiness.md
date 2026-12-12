# 0009: NFR readiness as a second rule family

Status: accepted (2026-12-11)

## Context

The design reported what blocks a migration and in what order to move. It did not address non-functional requirements beyond some maintainability metrics and a few security-related blockers.

## Decision

- Add **NFR readiness** rules beside the migration blocker rules, using the same YAML format, evidence and confidence levels.
- Categories: scalability, availability, maintainability, performance, security, observability.
- The report shows findings per category and what was **not assessed**. It gives no pass/fail score.
- v0.1 includes about 10 .NET rules covering scalability, observability and security. Other categories follow later.
- Security results from other scanners (SARIF) and dependency vulnerability data are to be imported, not reimplemented.

## Reasons

- Teams deciding on a migration need to see these risks as well as blockers.
- Static analysis finds indicators only. No finding does not prove that a system scales or is secure.

## Consequences

- v0.1 grows from about 3 weeks to about 4.
- Some indicators are the absence of something (for example, no tracing). These are only valid when the module was fully analysed.

## Not covered

- Runtime validation: load, latency, failover, penetration testing. Importing runtime evidence may come later.
- Checking a finished migration. Comparing a scan of the migrated code with the first scan is a possible later feature.

## Rejected

- An NFR pass/fail score.
- Building our own security scanner.
