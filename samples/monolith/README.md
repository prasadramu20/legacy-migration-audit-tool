# Sample monolith with shared tables

Written for this project. It is deliberately bad code; do not reuse it. Hosts and databases are fake.

Four parts that use each other's tables, so that an audit has data sharing to find ([plan](../../docs/plan-decomposition.md)).

| Project | Writes its SQL or mapping as |
|---|---|
| Depot.Common | a helper that runs SQL; a table name joined from constants |
| Depot.Orders | literals, joins, `string.Format`, interpolation, `StringBuilder`, a stored procedure, a table name built at run time |
| Depot.Customers | Entity Framework, by attribute and by convention |
| Depot.Inventory | SQL Server and Oracle syntax, `MERGE`, a `WITH` clause, `+=`, text that is not SQL |
| Depot.Reporting | a long constant, a LINQ to SQL attribute, two statements in one string |

`expected-tables.tsv` lists what should be found, with `?` where the code does not show the table. `.edmx` files and typed DataSets are not here yet; they are added with that milestone (D2). `../stubs/` stands in for Entity Framework so that the sample compiles without it.
