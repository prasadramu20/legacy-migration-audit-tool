# 0007: The LLM narrates only

Status: accepted (2026-12-11), implementation planned for v0.3

## Decision

- The LLM writes plain-language summaries, drafts the wave plan narrative and suggests module splits. It never parses code or creates findings.
- It connects through an OpenAI-compatible endpoint, and is tested with a local model.
- It receives findings and names, not source code, by default. The tool works fully without an LLM.

## Reasons

- Findings stay reproducible and checkable.
- Lower running cost.
- Legacy code is often confidential. Names can be sensitive too, so document what is sent.

## Rejected

- LLM-based parsing.
- A single hosted provider.
