# Spike: do Louvain groups make sense?

2026-12-13. **Result: yes, once hubs are set aside. They are suggestions, not stable facts.** Code: `spikes/Seams/`.

**Question.** Do Louvain groups on a public legacy application make sense to a reader?

BlogEngine.NET: 387 types, references between them taken from source.

| Run | Groups | Modularity | Same pairs under other visiting orders |
|---|---|---|---|
| All types | 21 | 0.53 | 46% to 68% |
| Without the 8 most used types | 22 | 0.72 | 47% to 84% |

With all types, the largest group holds 83 types around settings and utilities, which tells a reader little. Without the hubs, most groups read as features: file storage, packaging, widgets, roles, MetaWeblog, extensions, lookups. The largest (63 and 52 types) are still mixed.

That judgement is one reader's, from the names. Nobody who knows the application has checked it.

**What this changes**

- Set hubs aside before grouping, and list them as what to untangle first.
- Leave test projects out.
- A fixed order makes the result repeatable, but many pairs move under another order. Say so, or run several orders and show only what stays together.
- Write Louvain in this project: the spike's version is about 60 lines. No library is needed.

**Limits**

- One application. Betweenness was not tried.
- Run time was under 0.1 s here; this says nothing about a 1 million line estate.
