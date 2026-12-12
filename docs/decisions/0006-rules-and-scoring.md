# 0006: YAML rules and transparent scoring

Status: accepted (2026-12-11)

## Decision

- Blocker rules are YAML files with an ID, match pattern, severity, effort and remediation.
- Effort and risk come from a documented weighted formula over size, complexity, blocker count and test coverage, shown as S/M/L/XL bands.
- Coverage is imported from Cobertura or JaCoCo reports. Without one it is reported as unknown.

## Reasons

- Rules can be added without changing code.
- Users can check how a score was reached.
- Person-day estimates would claim more precision than the data supports.

## Rejected

- Hard-coded rules.
- Person-day estimates.
- LLM-produced scores.
