# Spike: SQL in compiled assemblies

2026-12-13. **Result: most of it is readable, if strings are followed through the method.** Code: `spikes/SqlInBinaries/`.

**Question.** How much SQL is still readable as string literals in IL, also when joined together?

Measured on the sample monolith (`samples/monolith/`, `expected-tables.tsv`, without the Entity Framework rows), with the tokenizer of [the SQL spike](d0-reading-sql.md). Debug and Release builds gave the same result.

| Method | Found of 27 | Wrong |
|---|---|---|
| IL, each literal by itself | 23 | 1 |
| IL, values followed along the stack | 26 | 0 |
| Source, constants and concatenation only | 21 | 5 |

The one miss is the stored procedure call, which is not SQL text.

Following values means: `String.Concat` and `String.Format`, `StringBuilder`, locals, and the literal given to a `static readonly` field. The source result is lower only because the spike's source reader does not follow locals or static fields.

**What this changes**

- Binaries do not need source for table usage. The report should still say what could not be read.
- The source path needs the same value following as the IL path.

**Limits**

- The sample was written for this project and is small. BlogEngine.NET has no compiled copy here, so no real binaries were measured.
- Branches are not followed: both arms of a condition are read in order.
- SQL held in resource files, configuration or another assembly's constants was not tried.
- Obfuscated assemblies were not tried.
