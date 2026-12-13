# Spike: reading table names from SQL

2026-12-13. **Result: yes, with a small tokenizer.** Code: `spikes/SqlReading/`.

**Question.** Can table names be read reliably from whole and partial SQL, including SQL Server and Oracle? Microsoft's ScriptDom parser (180.154.0) was compared with a tokenizer written for the spike.

**Hand-written corpus** (`spikes/SqlReading/corpus.tsv`), strings read exactly right:

| Group | Strings | Tokenizer | ScriptDom |
|---|---|---|---|
| SQL Server | 14 | 13 | 14 |
| Oracle | 9 | 9 | 1 |
| Partial | 14 | 14 | 3 |
| Prose that looks like SQL | 7 | 7 | 7 |

The one tokenizer miss is `DELETE o FROM Orders o ...`, where the table is reported as read and not written. It is a regression from the rules that reject prose, and D1 must fix it.

The tokenizer's rules were adjusted against this corpus and BlogEngine.NET, so these figures are the best case. SQL neither has seen will do worse.

**BlogEngine.NET** (81k lines, source): the tokenizer found tables in 157 strings and ScriptDom in 142. Against the 28 tables of its database script, the tokenizer found all that C# SQL strings name. Three `FileStore*` tables are reached through LINQ to SQL (D2), and two `Quick*` tables are not named in C# at all.

**What this changes**

- Use a tokenizer. No new dependency, and it handles Oracle and fragments.
- A table name with a prefix set at run time (`{0}Posts`) is common: it is every table in BlogEngine.NET. Report the name without the prefix, marked `inferred`, not as unknown.
- ScriptDom reads a lone word as a procedure call. It would need a filter in front of it.
- Stored procedures called with `CommandType.StoredProcedure` hold no SQL. They must be found from the command type.
- A constant must be credited to the method that uses it, not the place that declares it.
