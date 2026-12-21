# The removed public members (public-api-diff.txt, 354) against design §11.3

Made by a script at the Phase 9 gate: each removed line is put in a class by its type and name; a driver override counts as
'stays' only if the same member is still public on another type of the current build (apidump of the Release assemblies).

```

## A. §11.3, a row by name: 184
    72  [Obsolete] compatibility extension classes with text
    42  driver subclasses of the DDL builders, TableDdlBuilder
     7  RawSqlQueryBuilder, GetRawSqlQueryBuilder
     5  PropertyName
     5  Add
     5  ParameterGroupQueryBuilder
     4  Raw
     4  GetAlias
     4  QueryNames
     3  Alias
     3  string-returning helper Query
     3  QueryNameResolver
     2  PropertyOfName
     2  AddExpressionToResultset
     2  AddOrderByExpr
     2  ParameterName
     2  SuppressScalarProtection
     2  …Item.Expression (text)
     1  WhereParamPrefix
     1  string-returning helper Parameter
     1  string-returning helper Parameters
     1  ReferenceName
     1  string-returning helper Value
     1  AddUpdateColumnByExpression
     1  ParameterNames
     1  ParameterList
     1  SetColumnValueExpressions
     1  AddGroupByExpr
     1  …ByItem.Expression (text), its constructor
     1  SingleConditionBuilder.Value(string)
     1  AddUpdateColumnExpression
     1  GetParameterGroupBuilder
     1  ResolveNames

## B. §11.3 last row + §9.5: the string renderers of the language specifics (and their argument types): 74
    15  argument of GeometryFunction / GeometryPredicate
     6  FormatValue
     6  GeometryFunction
     6  GeometryPredicate
     6  GetSqlFunction
     5  SelectRequiresLimitWhenOffsetIsSet
     5  GeometryColumnDDL
     4  JsonExtract
     2  TerminateWithSemicolon
     2  ParameterInQueryPrefix
     2  PostBlock
     2  PostQueryInBlock
     2  PreBlock
     2  PreQueryInBlock
     2  TableAliasInSelect
     1  StatementTerminator
     1  RenderOgcGeometryFunction
     1  RenderOgcGeometryPredicate
     1  CloseLogOp
     1  GetAggFn
     1  GetLogOp
     1  GetOp

## C. a driver override gone, the member stays on SqlDbConnection: 37
     5  GetAlterTableQueryBuilder
     5  GetCreateTableBuilder
     5  GetDropIndexBuilder
     5  GetHierarchicalSelectQueryBuilder
     5  GetInsertQueryBuilder
     5  GetInsertSelectQueryBuilder
     2  GetDropTableBuilder
     2  GetDropViewBuilder
     2  GetSelectQueryBuilder
     1  GetUpdateQueryBuilder

## D. protected text-writing members of the builders (§11.0: the builders cannot be subclassed outside; §11.3 driver DDL subclasses; MIGRATION.md "classes that derive"): 50
     6  mQuery
     3  mName
     2  mDescriptor
     2  DdlBuilder
     2  HandleCompositeIndexColumns
     2  mDescriptors
     2  HasExpressionForAutoincrement
     2  BuildQuery
     2  ExpressionForAutoincrement
     1  NextParam
     1  mQueries
     1  mSpecifics
     1  mAddColumns
     1  mDropColumns
     1  AddColumnKeyword
     1  CreateDdlBuilder
     1  HandleAfterCreateQuery
     1  HandleCreateGeometryColumn
     1  HandleCreateQuery
     1  HandleDropQuery
     1  HandlePreDropQuery
     1  Prepare
     1  mIndex
     1  HandleCompositeIndex
     1  mSelectQuery
     1  mTable
     1  AppendDropTable
     1  NextAlias
     1  mColumnValueExpressions
     1  ParameterToken
     1  EmptyInsertClause
     1  BuildFrom
     1  BuildGroupBy
     1  BuildOrderBy
     1  BuildResultset
     1  TransformSubquery
         Gehtsoft.EF.Db.SqlDb.EntityQueries.ConditionEntityQueryBase :: property String NextParam {protected get; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: field List`1<String> mQueries
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: field SqlDbLanguageSpecifics mSpecifics
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: field TableDescriptor mDescriptor
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: field TableDescriptor+ColumnInfo[] mAddColumns
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: field TableDescriptor+ColumnInfo[] mDropColumns
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: property String AddColumnKeyword {protected get; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: property TableDdlBuilder DdlBuilder {protected get; protected set; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: protected virtual TableDdlBuilder CreateDdlBuilder()
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: protected virtual Void HandleAfterCreateQuery(TableDescriptor+ColumnInfo column)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: protected virtual Void HandleCreateGeometryColumn(TableDescriptor+ColumnInfo column)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: protected virtual Void HandleCreateQuery(TableDescriptor+ColumnInfo column)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: protected virtual Void HandleDropQuery(TableDescriptor+ColumnInfo column)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: protected virtual Void HandlePreDropQuery(TableDescriptor+ColumnInfo column)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.AlterTableQueryBuilder :: protected virtual Void Prepare()
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateIndexBuilder :: field CompositeIndex mIndex
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateIndexBuilder :: field String mQuery
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateIndexBuilder :: field TableDescriptor mDescriptor
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateIndexBuilder :: protected virtual Void HandleCompositeIndexColumns(StringBuilder builder, CompositeIndex index)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateTableBuilder :: field List`1<TableDescriptor> mDescriptors
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateTableBuilder :: field String mQuery
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateTableBuilder :: property TableDdlBuilder DdlBuilder {protected get; protected set; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateTableBuilder :: protected virtual Void HandleCompositeIndex(StringBuilder builder, TableDescriptor descriptor, CompositeIndex index)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateTableBuilder :: protected virtual Void HandleCompositeIndexColumns(StringBuilder builder, TableDescriptor descriptor, CompositeIndex index)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateViewBuilder :: field SelectQueryBuilder mSelectQuery
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateViewBuilder :: field String mName
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.CreateViewBuilder :: field String mQuery
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropIndexBuilder :: field String mName
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropIndexBuilder :: field String mQuery
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropIndexBuilder :: field String mTable
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropTableBuilder :: field List`1<TableDescriptor> mDescriptors
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropTableBuilder :: field String mQuery
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropTableBuilder :: protected virtual Void AppendDropTable(StringBuilder builder, TableDescriptor descriptor)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropViewBuilder :: field String mName
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.DropViewBuilder :: field String mQuery
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.HierarchicalSelectQueryBuilder :: property String NextAlias {protected get; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertQueryBuilder :: field Dictionary`2<String,String> mColumnValueExpressions
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertQueryBuilder :: field String ParameterToken
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertQueryBuilder :: property Boolean HasExpressionForAutoincrement {protected get; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertQueryBuilder :: property String EmptyInsertClause {protected get; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertQueryBuilder :: protected virtual String BuildQuery(StringBuilder leftSide, StringBuilder rightSide, TableDescriptor+ColumnInfo autoIncrement)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertQueryBuilder :: protected virtual String ExpressionForAutoincrement(TableDescriptor+ColumnInfo autoIncrement)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertSelectQueryBuilder :: property Boolean HasExpressionForAutoincrement {protected get; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertSelectQueryBuilder :: protected virtual String BuildQuery(StringBuilder leftSide, TableDescriptor+ColumnInfo autoIncrement)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.InsertSelectQueryBuilder :: protected virtual String ExpressionForAutoincrement(TableDescriptor+ColumnInfo autoIncrement)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder :: protected virtual StringBuilder BuildFrom()
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder :: protected virtual StringBuilder BuildGroupBy()
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder :: protected virtual StringBuilder BuildOrderBy()
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder :: protected virtual StringBuilder BuildResultset()
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.UpdateQueryBuilder :: protected virtual String TransformSubquery(String subquerySql)

## E. not in §11.3 by name, decided in a phase plan: 9
     7  Phase 7 decision 4 (FTS values bound by the generator)
     2  the text of a join ON (MIGRATION.md 1.x: JoinType + On)
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryBuilderEntity :: property String Expression {public set; }
         Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryBuilderEntity :: public Void SetJoin(TableJoinType type, String expression)
         Gehtsoft.EF.FTS.FtsSelectQueryBuilder :: property FtsSelectQueryBuilder+QueryParameter[] Params {public get; }
         Gehtsoft.EF.FTS.FtsSelectQueryBuilder :: public Void BindTo(SqlDbQuery query)
         Gehtsoft.EF.FTS.FtsSelectQueryBuilder+QueryParameter :: property Object Value {public get; }
         Gehtsoft.EF.FTS.FtsSelectQueryBuilder+QueryParameter :: property String Name {public get; }
         Gehtsoft.EF.FTS.FtsSelectQueryBuilder+QueryParameter :: property Type Type {public get; }
         Gehtsoft.EF.FTS.FtsSelectQueryBuilder+QueryParameter :: public Void .ctor()
         Gehtsoft.EF.FTS.FtsSelectQueryBuilder+QueryParameter :: type

## ?. UNCLASSIFIED: 0

total 354
```

## After the check, on NG's decision (2026-12-21): the kind of a query is the caller's

- removed: `Gehtsoft.EF.Db.SqlDb.SqlDbQuery :: property Boolean IsInsert {public get; }` and `Gehtsoft.EF.Db.SqlDb.IDbQuery :: property Boolean IsInsert`
  (the kind of a caller's text was guessed by `StartsWith("INSERT ")`; read only by the binder when it was not told). `EntityQuery.IsInsert` stays.
- changed: `UpdateQueryToTypeBinder.BindAndExecute(SqlDbQuery, Object, Boolean insert)` and `BindAndExecuteAsync(SqlDbQuery, Object, Boolean insert,
  Nullable<CancellationToken> token = null)`: `insert` required (was `bool? insert = null`).
