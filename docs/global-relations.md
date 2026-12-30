# Global Relations

Global Relations provide a persistent, SQL-backed data model that can join two or more SQL Server databases.

## Flow

1. An administrator registers one or more SQL Server connections.
2. Connection strings are encrypted with ASP.NET Core Data Protection before being stored in `DatabaseConnections`.
3. The administrator creates a relation with at least two endpoints.
4. Each endpoint specifies a database, schema, table and matching key column.
5. The application reads the source tables through their own connections.
6. The application materializes a new SQL table named `GlobalRel_<relation-name>` in the application's own database.
7. The relation definition is stored in:
   - `GlobalRelations`
   - `GlobalRelationEndpoints`
8. The generated table is registered in `DynamicTables` and therefore appears in Data Explorer and Self-Service Analytics.
9. Refreshing the relation rebuilds the global table from the source databases.
10. Deleting the relation removes the generated SQL table and relation metadata.

## Join behavior

The first endpoint is the base table. Additional endpoints are matched using their selected key value. The generated table uses aliases in its column names, for example:

- `HR__EmployeeId`
- `HR__Department`
- `Payroll__EmployeeId`
- `Payroll__Salary`

The current materialization uses a left-join style behavior: every base row is retained. If a matching key is missing in a later endpoint, its columns remain blank.

If a later endpoint has duplicate key values, the first matching row is used. This prevents uncontrolled Cartesian row multiplication in the generated table.

## Security

Only administrators can create, refresh or delete global relations because relation definitions can read from external databases and become globally available to all users.
