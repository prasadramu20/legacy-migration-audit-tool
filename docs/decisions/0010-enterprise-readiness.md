# 0010: Enterprise readiness: what goes in v0.1 and what waits

Status: accepted (2026-12-11)

## Context

A review against enterprise audit tools showed that the main gaps are in how people act on findings over time. Three things are hard to add later.

## Decision

In v0.1:

1. A stable fingerprint for each finding.
2. SARIF export.
3. Rule packs loaded from external folders, with versions.

In v0.4: finding triage (false positive, accepted risk, with a reason), baseline and trend, CI mode, CSV export.

Later, not yet assigned: business context per module, cross-application view, database analysis, Git history, dependency risk (end of life, vulnerabilities, licences), incremental scans, signed releases with a software bill of materials and an offline installer, published accuracy figures per rule.

Not planned for now: single sign-on, role-based access, multi-tenancy, hosted service.

## Reasons

- Triage and baselines depend on recognising the same finding across scans.
- SARIF is cheap if the finding model fits it from the start.
- Organisations need to flag their own internal frameworks.
- Administration features need a shared server and real users.

## Consequences

- v0.1 has more work in the same estimate of about 4 weeks, so it is tight.
- Whether v0.4 should come before the v0.3 React UI is still open.

## Rejected

- Adding triage and CI mode to v0.1.
