using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gehtsoft.EF.Db.SqlDb.OData
{
    internal class ODataToQuery
    {
        public enum ResultType
        {
            Array,
            OneValue,
            Plain
        }

        private const string DELIMETER = "$$$";
        public static readonly string ARRMARKER = "_$0_$1_$2_";

        private readonly ODataUri mUri;
        private readonly SqlDbConnection mConnection;
        private readonly EdmModelBuilder mModelBuilder;
        private EntityDescriptor mLastEntityDescriptor = null;
        private readonly Dictionary<string, EntityDescriptor> entityDescriptors = new Dictionary<string, EntityDescriptor>();

        internal ResultType ResultMode { get; private set; } = ResultType.Array;
        internal bool OneToMany { get; private set; } = false;
        internal EntityDescriptor MainEntityDescriptor { get { return mLastEntityDescriptor; } }

        internal int? Skip { get; private set; } = null;
        internal int? Top { get; private set; } = null;
        internal bool HasSkipToken { get; private set; } = false;

        internal void ForceTop(int top) => Top = top;

        // true while the query of $count=true is built: the columns of the result are left out and COUNT(*) is the result
        private bool mCounting;

        // the query built last, for the view of its values
        private SelectQueryBuilder mBuilt;

        /// <summary>
        /// The values of the command the query built last was prepared into, by their names in its text (decision 8 of
        /// CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md). The translation names no value; the view is kept for the tests
        /// that look a value up by the name they find in the text. Read after <c>PrepareQuery</c>.
        /// </summary>
        internal IDictionary<string, object> BindParams
        {
            get
            {
                var values = new Dictionary<string, object>();
                if (mBuilt?.Compiled != null)
                    foreach (CompiledParameter parameter in mBuilt.Compiled.Parameters)
                        if (parameter.HasValue)
                            values[parameter.Name] = parameter.Value;
                return new ReadOnlyDictionary<string, object>(values);
            }
        }

        public ODataToQuery(EdmModelBuilder modelBuilder, ODataUri uriParser, SqlDbConnection connection)
        {
            mModelBuilder = modelBuilder;
            mUri = uriParser;
            mConnection = connection;
        }

        public SelectQueryBuilder BuildQuery(bool withoutSorting = false) => BuildQuery(withoutSorting, false);

        /// <summary>
        /// Builds the query; for <c>$count=true</c> (<paramref name="forCount"/>) the query of the same rows with
        /// COUNT(*) as its result (decision 5 of CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md).
        /// </summary>
        internal SelectQueryBuilder BuildQuery(bool withoutSorting, bool forCount)
        {
            mCounting = forCount;
            SelectQueryBuilder builder = null;
            SelectQueryBuilder mainBuilder = null;
            EntityDescriptor entityDescriptor = null;

            int i = 0;
#pragma warning disable S2259 // Null pointers should not be dereferenced 
            // false positive - they don't know that mUri.Path cannot be empty
            foreach (ODataPathSegment segment in mUri.Path)
            {
                if (i == 0)
                {
                    if (!(segment is EntitySetSegment firstSegment))
                        throw new EfODataException(EfODataExceptionCode.BadPath);
                    mainBuilder = builder = CreateBuilder(firstSegment.EntitySet.Name + "_Type", out entityDescriptor);
                    mLastEntityDescriptor = entityDescriptor;
                    ResultMode = ResultType.Array;
                }
                else
                {
                    if (segment is KeySegment keySegment)
                    {
                        foreach (KeyValuePair<string, object> keyPair in keySegment.Keys)
                        {
                            SqlExpr key = keyPair.Value is int intValue ? new SqlValue(intValue, DbType.Int32) : new SqlValue(keyPair.Value.ToString(), DbType.String);
                            builder.Where.And().Property(entityDescriptor.TableDescriptor[keyPair.Key]).Is(CmpOp.Eq).Expression(key);
                        }
                        ResultMode = ResultType.OneValue;
                    }
                    else if (segment is CountSegment)
                    {
                        ResultMode = ResultType.Plain;
                        builder.AddToResultset(AggFn.Count);
                    }
                    else if (segment is NavigationPropertySegment navigationPropertySegment)
                    {
                        if (navigationPropertySegment.EdmType is IEdmEntityType entytyType)
                        {
                            builder.AddToResultset(entityDescriptor.TableDescriptor[navigationPropertySegment.Identifier]);
                            string name = entytyType.Name;

                            SelectQueryBuilder builderOld = builder;
                            SelectQueryBuilder builderNew = CreateBuilder(name, out entityDescriptor);
                            builderNew.Where.And().Property(entityDescriptor.TableDescriptor.PrimaryKey).Is(CmpOp.In).Query(builderOld);

                            mainBuilder = builder = builderNew;
                            mLastEntityDescriptor = entityDescriptor;

                            ResultMode = ResultType.OneValue;
                        }
                        else if (navigationPropertySegment.EdmType is EdmCollectionType collection)
                        {
                            if (collection.ElementType.Definition is IEdmEntityType innerEntytyType)
                            {
                                string referFieldName = entityDescriptor.EntityType.Name;
                                builder.AddToResultset(entityDescriptor.TableDescriptor.PrimaryKey);
                                string name = innerEntytyType.Name;

                                SelectQueryBuilder builderOld = builder;
                                SelectQueryBuilder builderNew = CreateBuilder(name, out entityDescriptor);
                                builderNew.Where.And().Property(entityDescriptor.TableDescriptor[referFieldName]).Is(CmpOp.In).Query(builderOld);

                                mainBuilder = builder = builderNew;
                                mLastEntityDescriptor = entityDescriptor;

                                ResultMode = ResultType.Array;
                            }
                        }
                    }
                    else if (segment is PropertySegment propertySegment)
                    {
                        ResultMode = ResultType.Plain;
                        builder.AddToResultset(entityDescriptor.TableDescriptor[propertySegment.Identifier]);
                    }
                }
                i++;
            }

            if (mUri.SelectAndExpand != null)
            {
                ProcessSelectAndExpand(builder, entityDescriptor, mUri.SelectAndExpand);
                if (!mUri.SelectAndExpand.AllSelected && !mCounting)
                {
                    int pagingLimit = mModelBuilder.EntityPagingLimitByName(entityDescriptor.EntityType.Name + "_Type");
                    if (pagingLimit > 0)
                    {
                        string primaryKeyName = null;
                        foreach (var property in entityDescriptor.TableDescriptor)
                        {
                            if (property.PrimaryKey)
                            {
                                primaryKeyName = property.ID;
                                break;
                            }
                        }
                        if (primaryKeyName != null)
                        {
                            SqlExpr primaryKey = mainBuilder.Where.ColumnExpression(AggFn.None, null, entityDescriptor.TableDescriptor[primaryKeyName]);
                            bool found = false;
                            foreach (SelectQueryBuilderResultsetItem item in mainBuilder.Resultset)
                            {
                                if (primaryKey.Equals(item.Node))
                                {
                                    found = true;
                                    break;
                                }
                            }
                            if (!found)
                            {
                                mainBuilder.AddToResultset(entityDescriptor.TableDescriptor[primaryKeyName]);
                            }
                        }
                    }
                }
            }

            if (mUri.Filter != null)
            {
                ProcessFilter(builder, entityDescriptor, mUri.Filter);
            }

            if (mUri.OrderBy != null && !withoutSorting)
            {
                if (this.ResultMode != ResultType.Array)
                {
                    throw new EfODataException(EfODataExceptionCode.QueryOptionsFault);
                }
                ProcessOrderBy(builder, entityDescriptor, mUri.OrderBy);
            }

            if (mUri.Skip.HasValue)
            {
                if (this.ResultMode != ResultType.Array)
                {
                    throw new EfODataException(EfODataExceptionCode.QueryOptionsFault);
                }
                if (OneToMany)
                    this.Skip = (int)mUri.Skip.Value;
                else
                    mainBuilder.Skip = (int)mUri.Skip.Value;
            }

            if (mUri.Top.HasValue)
                Top = (int)mUri.Top.Value;
            if (mUri.Skip.HasValue)
                Skip = (int)mUri.Skip.Value;

            if (!string.IsNullOrEmpty(mUri.SkipToken))
            {
                HasSkipToken = true;
                if (this.ResultMode != ResultType.Array)
                    throw new EfODataException(EfODataExceptionCode.QueryOptionsFault);
                
                int pagingLimit = mModelBuilder.EntityPagingLimitByName(MainEntityDescriptor.EntityType.Name + "_Type");
                
                if (pagingLimit <= 0)
                    throw new EfODataException(EfODataExceptionCode.SkiptokenWithoutPagingLimit);

                var token = mUri.SkipToken;
                string[] parts = token.Split(',');
                for (int p = 0; p < parts.Length; p++)
                {
                    var part = parts[p];
                    bool last = (p == parts.Length - 1);

                    int ix = part.IndexOf(':');
                    if (ix > 0 && ix != part.Length - 1)
                    {
                        //it is property : value
                        var id = part.Substring(0, ix);
                        var value = part.Substring(ix + 1);
                        var field = MainEntityDescriptor.TableDescriptor[id];

                        builder.Where.And().Property(field).Is(last ? CmpOp.Gt : CmpOp.Ge).Expression(Value(ParseToken(value, field.PropertyAccessor.PropertyType)));
                    }
                    else
                    {
                        //it is value
                        var pk = MainEntityDescriptor.TableDescriptor.PrimaryKey;
                        if (pk == null)
                            throw new EfODataException(EfODataExceptionCode.SkiptokenWithoutId);
                        builder.Where.And().Property(pk).Is(CmpOp.Gt).Expression(Value(ParseToken(token, pk.PropertyAccessor.PropertyType)));
                    }
                }
            }
#pragma warning restore S2259 // Null pointers should not be dereferenced 
            if (mCounting)
                mainBuilder.AddToResultset(AggFn.Count);
            mBuilt = mainBuilder;
            return mainBuilder;
        }

        private static object ParseToken(string token, Type type)
        {
            if (type == typeof(string))
                return token;
            else if (type == typeof(int))
                return int.Parse(token);
            else if (type == typeof(double))
                return double.Parse(token);
            else if (type == typeof(uint))
                return uint.Parse(token);
            else if (type == typeof(long))
                return long.Parse(token);
            else if (type == typeof(ulong))
                return ulong.Parse(token);
            else if (type == typeof(Guid))
                return Guid.Parse(token);
            else
                throw new ArgumentException("The type is not supported", nameof(type));
        }

        private void ProcessOrderBy(QueryBuilder.SelectQueryBuilder builder, EntityDescriptor entityDescriptor, OrderByClause clause)
        {
            if (clause.Expression is SingleValuePropertyAccessNode node)
            {
                string propertyName = node.Property.Name;
                SortDir sortDir = clause.Direction == OrderByDirection.Ascending ? SortDir.Asc : SortDir.Desc;
                TableDescriptor tableDescriptor = entityDescriptor.TableDescriptor;
                EntityDescriptor localEntityDescriptor = null;

                if (node.Source is SingleNavigationNode navNode)
                {
                    if (navNode.EntityTypeReference.Definition is EdmEntityType edmType)
                    {
                        string name = edmType.Name;
                        CreateBuilder(name, out localEntityDescriptor);
                        tableDescriptor = localEntityDescriptor.TableDescriptor;
                    }
                    else
                    {
                        throw new EfODataException(EfODataExceptionCode.UnknownEdmType);
                    }
                }

                if (!tableDescriptor.TryGetValue(propertyName, out TableDescriptor.ColumnInfo column))
                    column = null;

                if (column == null)
                {
                    try
                    {
                        propertyName = mModelBuilder.NameByField(entityDescriptor.EntityType, node.Property.Name);
                        column = entityDescriptor.TableDescriptor[propertyName];
                    }
                    catch { }
                }
                if (column == null && node.Property.Name.EndsWith("ID"))
                {
                    try
                    {
                        int index = node.Property.Name.LastIndexOf("ID");
                        propertyName = node.Property.Name.Substring(0, index);
                        column = entityDescriptor.TableDescriptor[propertyName];
                    }
                    catch { }
                }
                if (column == null)
                {
                    throw new EfODataException(EfODataExceptionCode.UnknownOperator, node.Property.Name);
                }

                // check whether entity of the column is added to the builder
                QueryBuilderEntity columnEntity = null;
                foreach (QueryBuilderEntity entity in builder.Entities)
                {
                    if (entity.Table == column.Table)
                    {
                        columnEntity = entity;
                        break;
                    }
                }
                // if not added
                if (columnEntity == null && localEntityDescriptor != null)
                {
                    // then just add it without select fields
                    builder.AddTable(localEntityDescriptor.TableDescriptor, true);
                }

                builder.AddOrderBy(column, sortDir);

                if (clause.ThenBy != null)
                    ProcessOrderBy(builder, entityDescriptor, clause.ThenBy);
            }
            else
            {
                throw new EfODataException(EfODataExceptionCode.UnknownEdmType);
            }
        }

        private void ProcessFilter(QueryBuilder.SelectQueryBuilder builder, EntityDescriptor entityDescriptor, FilterClause clause)
        {
            builder.Where.AddCondition(LogOp.And, AsCondition(Translate(clause.Expression, builder.Where, entityDescriptor)));
        }

        private SqlFunctionId GetFunctionId(string name)
        {
            switch (name)
            {
                case "contains":
                case "endswith":
                case "startswith":
                    return SqlFunctionId.Like;
                case "toupper":
                    return SqlFunctionId.Upper;
                case "tolower":
                    return SqlFunctionId.Lower;
                case "trim":
                    return SqlFunctionId.Trim;
                case "concat":
                    return SqlFunctionId.Concat;
                case "year":
                    return SqlFunctionId.Year;
                case "month":
                    return SqlFunctionId.Month;
                case "day":
                    return SqlFunctionId.Day;
                case "hour":
                    return SqlFunctionId.Hour;
                case "minute":
                    return SqlFunctionId.Minute;
                case "second":
                    return SqlFunctionId.Second;
                case "round":
                    return SqlFunctionId.Round;
            }
            throw new ArgumentException($"Unsupported function {name}. Try matchesPattern, contains, endswith, startswith, toupper, tolower, trim, trimleft, concat", nameof(name));
        }

        // ---- the translation of $filter into nodes (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md step 3) ----

        /// <summary>
        /// A constant of OData as a value, typed as the values were bound before the translation (rule 3 of the plan):
        /// <c>int</c>, <c>double</c>, <c>bool</c> and <c>DateTime</c> as they are, <c>DateTimeOffset</c> as its local
        /// time, an <c>Edm.Date</c> (<c>DateOnly</c>) as the midnight of the day, a null as a null string, anything else
        /// as its text.
        /// </summary>
        internal static SqlExpr Value(object value)
        {
            switch (value)
            {
                case null:
                    return new SqlValue(null, DbType.String);
                case int intValue:
                    return new SqlValue(intValue, DbType.Int32);
                case double doubleValue:
                    return new SqlValue(doubleValue, DbType.Double);
                case bool boolValue:
                    return new SqlValue(boolValue, DbType.Boolean);
                case DateTime dateTimeValue:
                    return new SqlValue(dateTimeValue, DbType.DateTime);
                case DateTimeOffset dateTimeOffsetValue:
                    return new SqlValue(dateTimeOffsetValue.LocalDateTime, DbType.DateTime);
                case DateOnly dateValue:    // ODL 9 delivers Edm.Date literals as System.DateOnly
                    return new SqlValue(dateValue.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), DbType.DateTime);
                default:
                    return new SqlValue(value.ToString(), DbType.String);
            }
        }

        // A boolean value where a condition is expected is value = true (decision 2 of the plan): a bare boolean column
        // is not a condition on SQL Server and Oracle.
        private static SqlExpr AsCondition(SqlExpr expression)
        {
            if (!expression.IsCondition && expression.DbType == DbType.Boolean)
                return new SqlBinary(SqlBinaryOp.Eq, expression, new SqlValue(true, DbType.Boolean));
            return expression;
        }

        private static bool IsNullConstant(QueryNode node)
        {
            while (node is ConvertNode convert)
                node = convert.Source;
            return node is ConstantNode constant && constant.Value == null;
        }

        private SqlExpr TranslateCall(SingleValueFunctionCallNode func, ConditionBuilder where, EntityDescriptor entityDescriptor)
        {
            SqlFunctionId funcId = GetFunctionId(func.Name);
            List<SqlExpr> args = new List<SqlExpr>();
            foreach (QueryNode node in func.Parameters)
                args.Add(Translate(node, where, entityDescriptor));

            switch (funcId)
            {
                case SqlFunctionId.Like:
                    {
                        if (args.Count != 2)
                            throw new ArgumentException($"Function {func.Name} should have two parameters");
                        bool prefix = func.Name == "contains" || func.Name == "endswith";
                        bool suffix = func.Name == "contains" || func.Name == "startswith";
                        SqlExpr pattern;
                        if (args[1] is SqlValue value)
                        {
                            // a constant: the mask goes into the value
                            pattern = new SqlValue((prefix ? "%" : "") + (string)value.Value + (suffix ? "%" : ""), DbType.String);
                        }
                        else
                        {
                            // an expression: '%' || expression || '%', nested to the left
                            pattern = args[1];
                            if (prefix)
                                pattern = new SqlBinary(SqlBinaryOp.Concat, SqlLiteral.LibraryString("%"), pattern);
                            if (suffix)
                                pattern = new SqlBinary(SqlBinaryOp.Concat, pattern, SqlLiteral.LibraryString("%"));
                        }
                        return new SqlBinary(SqlBinaryOp.Like, args[0], pattern);
                    }
                case SqlFunctionId.Trim:
                case SqlFunctionId.TrimLeft:
                case SqlFunctionId.Upper:
                case SqlFunctionId.Lower:
                    if (args.Count != 1)
                        throw new ArgumentException($"Function {func.Name} should have one parameter");
                    break;
            }

            return new SqlCall(funcId, args.ToArray());
        }

        private SqlExpr TranslateBinary(BinaryOperatorNode binaryNode, ConditionBuilder where, EntityDescriptor entityDescriptor)
        {
            SqlExpr left = Translate(binaryNode.Left, where, entityDescriptor);
            SqlExpr right = Translate(binaryNode.Right, where, entityDescriptor);

            switch (binaryNode.OperatorKind)
            {
                case BinaryOperatorKind.Equal:
                case BinaryOperatorKind.NotEqual:
                    {
                        // eq null / ne null is a check of null (decision 7)
                        bool negated = binaryNode.OperatorKind == BinaryOperatorKind.NotEqual;
                        if (IsNullConstant(binaryNode.Right))
                            return new SqlIsNull(left, negated);
                        if (IsNullConstant(binaryNode.Left))
                            return new SqlIsNull(right, negated);
                        return new SqlBinary(negated ? SqlBinaryOp.Neq : SqlBinaryOp.Eq, left, right);
                    }
                case BinaryOperatorKind.GreaterThan:
                    return new SqlBinary(SqlBinaryOp.Gt, left, right);
                case BinaryOperatorKind.GreaterThanOrEqual:
                    return new SqlBinary(SqlBinaryOp.Ge, left, right);
                case BinaryOperatorKind.LessThan:
                    return new SqlBinary(SqlBinaryOp.Ls, left, right);
                case BinaryOperatorKind.LessThanOrEqual:
                    return new SqlBinary(SqlBinaryOp.Le, left, right);
                case BinaryOperatorKind.Or:
                    return SqlLogical.Combine(SqlLogicalOp.Or, AsCondition(left), AsCondition(right));
                case BinaryOperatorKind.And:
                    return SqlLogical.Combine(SqlLogicalOp.And, AsCondition(left), AsCondition(right));
                case BinaryOperatorKind.Add:
                    return new SqlBinary(SqlBinaryOp.Add, left, right);
                case BinaryOperatorKind.Subtract:
                    return new SqlBinary(SqlBinaryOp.Subtract, left, right);
                case BinaryOperatorKind.Divide:
                    return new SqlBinary(SqlBinaryOp.Divide, left, right);
                case BinaryOperatorKind.Multiply:
                    return new SqlBinary(SqlBinaryOp.Multiply, left, right);
                default:
                    throw new EfODataException(EfODataExceptionCode.UnknownOperator);
            }
        }

        private SqlExpr Translate(QueryNode node, ConditionBuilder where, EntityDescriptor entityDescriptor)
        {
            if (node is SingleValueFunctionCallNode func)
            {
                return TranslateCall(func, where, entityDescriptor);
            }
            else if (node is UnaryOperatorNode unar)
            {
                SqlExpr operand = Translate(unar.Operand, where, entityDescriptor);
                switch (unar.OperatorKind)
                {
                    case UnaryOperatorKind.Negate:
                        return new SqlUnary(SqlUnaryOp.Negate, operand);
                    case UnaryOperatorKind.Not:
                        return new SqlNot(AsCondition(operand));
                    default:
                        return operand;
                }
            }
            else if (node is InNode inNode)
            {
                SqlExpr left = Translate(inNode.Left, where, entityDescriptor);
                if (Translate(inNode.Right, where, entityDescriptor) is SqlValueList list)
                    return new SqlIn(left, list);
                throw new EfODataException(EfODataExceptionCode.UnknownOperator);
            }
            else if (node is BinaryOperatorNode binaryNode)
            {
                return TranslateBinary(binaryNode, where, entityDescriptor);
            }
            else if (node is SingleValuePropertyAccessNode prop)
            {
                string propertyName = prop.Property.Name;
                TableDescriptor.ColumnInfo column = null;
                try
                {
                    column = entityDescriptor.TableDescriptor[propertyName];
                }
                catch { }
                if (column == null)
                {
                    try
                    {
                        propertyName = mModelBuilder.NameByField(entityDescriptor.EntityType, prop.Property.Name);
                        column = entityDescriptor.TableDescriptor[propertyName];
                    }
                    catch { }
                }
                if (column == null && prop.Property.Name.EndsWith("ID"))
                {
                    try
                    {
                        int index = prop.Property.Name.LastIndexOf("ID");
                        propertyName = prop.Property.Name.Substring(0, index);
                        column = entityDescriptor.TableDescriptor[propertyName];
                    }
                    catch { }
                }
                if (column == null)
                {
                    throw new EfODataException(EfODataExceptionCode.UnknownOperator, prop.Property.Name);
                }
                return where.ColumnExpression(AggFn.None, null, column);
            }
            else if (node is ConstantNode constant)
            {
                return Value(constant.Value);
            }
            else if (node is CollectionConstantNode constantCollection)
            {
                return new SqlValueList(constantCollection.Items.Select(item => Translate(item, where, entityDescriptor)));
            }
            else if (node is ConvertNode convertNode)
            {
                return Translate(convertNode.Source, where, entityDescriptor);
            }
            throw new EfODataException(EfODataExceptionCode.UnknownOperator);
        }

        // the columns of the result; the query of $count=true has none (its result is COUNT(*))
        private void AddColumn(SelectQueryBuilder builder, TableDescriptor.ColumnInfo column, string alias = null)
        {
            if (!mCounting)
                builder.AddToResultset(column, alias);
        }

        private void AddColumns(SelectQueryBuilder builder, TableDescriptor table, string prefix)
        {
            if (!mCounting)
                builder.AddToResultset(table, prefix);
        }

        private void ProcessSelectAndExpand(SelectQueryBuilder builder, EntityDescriptor entityDescriptor, SelectExpandClause clause, string prefix = "")
        {
            bool allSelected = clause.AllSelected;
            foreach (SelectItem item in clause.SelectedItems)
            {
                if (item is PathSelectItem pathSelectItem)
                {
                    if (!allSelected)
                    {
                        foreach (ODataPathSegment pathSegment in pathSelectItem.SelectedPath)
                        {
                            if (prefix.Length > 0)
                            {
                                string ident = mModelBuilder.FieldByName(entityDescriptor.EntityType, pathSegment.Identifier);
                                AddColumn(builder, entityDescriptor.TableDescriptor[pathSegment.Identifier], $"{prefix}{ident}");
                            }
                            else
                                AddColumn(builder, entityDescriptor.TableDescriptor[pathSegment.Identifier]);
                        }
                    }
                }
                else if (item is ExpandedNavigationSelectItem navigationSelectItem)
                {
                    string identifier = navigationSelectItem.PathToNavigationProperty.FirstSegment.Identifier;

                    if (navigationSelectItem.PathToNavigationProperty.FirstSegment is NavigationPropertySegment navigationPropertySegment)
                    {
                        if (!allSelected)
                        {
                            if (prefix.Length > 0)
                            {
                                string ident = mModelBuilder.FieldByName(entityDescriptor.EntityType, identifier);
                                AddColumn(builder, entityDescriptor.TableDescriptor[identifier], $"{prefix}{ident}");
                            }
                            else
                                AddColumn(builder, entityDescriptor.TableDescriptor[identifier]);
                        }
                        else if (prefix.Length == 0) AddColumns(builder, entityDescriptor.TableDescriptor, "");

                        if (navigationPropertySegment.EdmType is IEdmEntityType entytyType)
                        {
                            string name = entytyType.Name;
                            CreateBuilder(name, out EntityDescriptor localEntityDescriptor);
                            QueryBuilderEntity found = null;
                            foreach (QueryBuilderEntity qitem in builder.Entities)
                            {
                                if (entityDescriptor.TableDescriptor.Name == qitem.Table.Name)
                                {
                                    found = qitem;
                                    break;
                                }
                            }
                            builder.AddTable(localEntityDescriptor.TableDescriptor, localEntityDescriptor.TableDescriptor.PrimaryKey, TableJoinType.Inner, found, entityDescriptor.TableDescriptor[identifier]);
                            string newPrefix = $"{prefix}{identifier}{DELIMETER}";

                            entityDescriptors.Add(newPrefix, localEntityDescriptor);
                            if (navigationSelectItem.SelectAndExpand.AllSelected)
                                AddColumns(builder, localEntityDescriptor.TableDescriptor, newPrefix);
                            if (navigationSelectItem.FilterOption != null)
                                ProcessFilter(builder, localEntityDescriptor, navigationSelectItem.FilterOption);
                            ProcessSelectAndExpand(builder, localEntityDescriptor, navigationSelectItem.SelectAndExpand, newPrefix);
                        }
                        else if (navigationPropertySegment.EdmType is EdmCollectionType collection)
                        {
                            if (collection.ElementType.Definition is IEdmEntityType innerEntytyType)
                            {
                                string name = innerEntytyType.Name;
                                CreateBuilder(name, out EntityDescriptor localEntityDescriptor);
                                builder.AddTable(localEntityDescriptor.TableDescriptor, true);
                                string newPrefix = $"{prefix}{ARRMARKER}{identifier}{DELIMETER}";

                                OneToMany = true;

                                entityDescriptors.Add(newPrefix, localEntityDescriptor);
                                if (navigationSelectItem.SelectAndExpand.AllSelected)
                                {
                                    AddColumns(builder, localEntityDescriptor.TableDescriptor, newPrefix);
                                }

                                if (navigationSelectItem.FilterOption != null)
                                    ProcessFilter(builder, localEntityDescriptor, navigationSelectItem.FilterOption);
                                if (navigationSelectItem.OrderByOption != null)
                                    ProcessOrderBy(builder, localEntityDescriptor, navigationSelectItem.OrderByOption);
                                ProcessSelectAndExpand(builder, localEntityDescriptor, navigationSelectItem.SelectAndExpand, newPrefix);
                            }
                        }
                    }
                }
            }
        }

        private SelectQueryBuilder CreateBuilder(string edmName, out EntityDescriptor entityDescriptor)
        {
            Type entityType = mModelBuilder.EntityTypeByName(edmName);
            if (entityType == null)
                throw new EfODataException(EfODataExceptionCode.NoEntityInBuildQuery);
            entityDescriptor = AllEntities.Inst[entityType];
            SelectQueryBuilder builder = mConnection.GetSelectQueryBuilder(entityDescriptor.TableDescriptor);
            // a boolean value where a condition is expected is value = true, a condition where a value is expected a CASE
            // on the dialects without a boolean value (decision 2 of CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md)
            builder.NormalizesBooleans = true;
            return builder;
        }

        public object Bind(SqlDbQuery query)
        {
            XmlSerializableDictionary result = new XmlSerializableDictionary();
            int fieldCount = query.FieldCount;
            EntityDescriptor entityDescriptor;
            for (int i = 0; i < fieldCount; i++)
            {
                string name = query.Field(i).Name;
                XmlSerializableDictionary placeTo = result;

                if (name.IndexOf(DELIMETER) > 0)
                {
                    string fullPrefix = name.Substring(0, name.LastIndexOf(DELIMETER) + DELIMETER.Length);
                    entityDescriptor = entityDescriptors[fullPrefix];
                    name = name.Substring(name.LastIndexOf(DELIMETER) + DELIMETER.Length);

                    string[] subnames = fullPrefix.Substring(0, fullPrefix.Length - DELIMETER.Length).Split(new string[] { DELIMETER }, StringSplitOptions.None);
                    for (int j = 0; j < subnames.Length; j++)
                    {
                        string subname = subnames[j];
                        bool add = true;
                        XmlSerializableDictionary newPlaceTo = null;

                        if (placeTo.ContainsKey(subname))
                        {
                            if (placeTo[subname] is XmlSerializableDictionary existingDict)
                            {
                                newPlaceTo = existingDict;
                            }
                            else
                            {
                                add = false;
                            }
                        }
                        if (newPlaceTo == null)
                        {
                            newPlaceTo = new XmlSerializableDictionary();
                            if (add)
                                placeTo.Add(subname, newPlaceTo);
                            else
                                placeTo[subname] = newPlaceTo;
                        }
                        placeTo = newPlaceTo;
                    }
                }
                else
                {
                    entityDescriptor = mLastEntityDescriptor;
                }

                object value = query.GetValue(i);
                string nameOrg = name;
                name = mModelBuilder.NameByField(entityDescriptor.EntityType, name);

                if (name != null)
                {
                    if (value != null)
                    {
                        if (value.GetType().FullName == "System.DBNull")
                        {
                            if (mModelBuilder.TypeByName(entityDescriptor.EntityType, name) == null)
                            {
                                //continue; // for foreign keys
                                name = nameOrg;
                            }
                            value = null;
                        }
                        else
                        {
                            Type toType = mModelBuilder.TypeByName(entityDescriptor.EntityType, name);
                            if (toType != null)
                            {
                                value = query.LanguageSpecifics.TranslateValue(value, toType);
                            }
                            else
                            {
                                //continue; // for foreign keys
                                name = nameOrg;
                            }
                        }
                    }
                }
                else
                {
                    name = query.Field(i).Name;
                }

                if (ResultMode == ResultType.Plain) return value;

                if (!placeTo.ContainsKey(name))
                    placeTo.Add(name, value);
            }
            return result;
        }
    }
}