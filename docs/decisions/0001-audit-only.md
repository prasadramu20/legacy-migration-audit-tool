# 0001: Audit only, read-only

Status: accepted (2026-12-11)

## Decision

The tool audits legacy estates. It never converts, rewrites or modifies the code it analyses. It reports blockers, risks, effort bands and a wave plan, with remediation advice.

## Reasons

- Keeps the scope achievable across several stacks.
- Read-only behaviour is easier to trust with someone's code.

## Rejected

- A migration or code conversion tool.
