using System;
using System.Collections.Generic;
using System.Data;
using System.Text.RegularExpressions;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// An aggregate: COUNT(*) when the argument is null; DISTINCT is explicit (today the low-level
    /// <c>AggFn.Count</c> of a column renders COUNT(DISTINCT x); the facades set the flag to match).
    /// </summary>
    internal sealed class SqlAggregate : SqlExpr
    {
        public SqlAggregate(AggFn function, SqlExpr argument, bool distinct = false)
        {
            if (function == AggFn.None)
                throw new ArgumentException("AggFn.None is not an aggregate", nameof(function));
            if (argument == null && function != AggFn.Count)
                throw new ArgumentException($"{function} needs an argument", nameof(argument));
            Function = function;
            Argument = argument;
            Distinct = distinct;
        }

        public AggFn Function { get; }
        public SqlExpr Argument { get; }
        public bool Distinct { get; }

        internal override bool HasAggregate => true;
        internal override DbType? DbType => Function == AggFn.Count ? System.Data.DbType.Int32 : Argument.DbType;

        internal override IEnumerable<SqlExpr> Children
        {
            get
            {
                if (Argument != null)
                    yield return Argument;
            }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr argument = Map(Argument, map, ref changed);
            return changed ? new SqlAggregate(Function, argument, Distinct) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlAggregate a && a.Function == Function && a.Distinct == Distinct && Equals(a.Argument, Argument);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlAggregate), Function, Distinct, Argument);
    }

    /// <summary>A function of the portable set (<see cref="SqlFunctionId"/>), rendered by the dialect.</summary>
    internal sealed class SqlCall : SqlExpr
    {
        public SqlCall(SqlFunctionId function, IEnumerable<SqlExpr> arguments, DbType? resultType = null)
        {
            Function = function;
            Arguments = Freeze(arguments ?? Array.Empty<SqlExpr>(), nameof(arguments));
            ResultType = resultType;
        }

        public SqlCall(SqlFunctionId function, params SqlExpr[] arguments) : this(function, (IEnumerable<SqlExpr>)arguments)
        {
        }

        public SqlFunctionId Function { get; }
        public IReadOnlyList<SqlExpr> Arguments { get; }

        /// <summary>The result type when the caller states it; otherwise it follows from the function.</summary>
        public DbType? ResultType { get; }

        public static bool IsAggregateFunction(SqlFunctionId function) =>
            function == SqlFunctionId.Sum || function == SqlFunctionId.Avg || function == SqlFunctionId.Min ||
            function == SqlFunctionId.Max || function == SqlFunctionId.Count;

        internal override bool HasAggregate => IsAggregateFunction(Function) || base.HasAggregate;
        internal override bool IsCondition => Function == SqlFunctionId.Like;

        internal override DbType? DbType
        {
            get
            {
                if (ResultType != null)
                    return ResultType;
                switch (Function)
                {
                    case SqlFunctionId.ToString:
                    case SqlFunctionId.Trim:
                    case SqlFunctionId.TrimLeft:
                    case SqlFunctionId.TrimRight:
                    case SqlFunctionId.Upper:
                    case SqlFunctionId.Lower:
                    case SqlFunctionId.Concat:
                    case SqlFunctionId.Left:
                        return System.Data.DbType.String;
                    case SqlFunctionId.ToDate:
                    case SqlFunctionId.ToTimestamp:
                    case SqlFunctionId.Now:
                        return System.Data.DbType.DateTime;
                    case SqlFunctionId.ToInteger:
                    case SqlFunctionId.Count:
                    case SqlFunctionId.Year:
                    case SqlFunctionId.Month:
                    case SqlFunctionId.Day:
                    case SqlFunctionId.Hour:
                    case SqlFunctionId.Minute:
                    case SqlFunctionId.Second:
                    case SqlFunctionId.Length:
                        return System.Data.DbType.Int32;
                    case SqlFunctionId.LinuxSeconds:
                        return System.Data.DbType.Int64;
                    case SqlFunctionId.ToDouble:
                    case SqlFunctionId.Avg:
                        return System.Data.DbType.Double;
                    case SqlFunctionId.Like:
                        return System.Data.DbType.Boolean;
                    default:
                        return Arguments.Count > 0 ? Arguments[0].DbType : null;
                }
            }
        }

        internal override IEnumerable<SqlExpr> Children => Arguments;

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            var arguments = Map(Arguments, map, ref changed);
            return changed ? new SqlCall(Function, arguments, ResultType) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlCall c && c.Function == Function && c.ResultType == ResultType && SameList(c.Arguments, Arguments);
        private protected override int HashNode() => SqlHash.Of(Arguments, SqlHash.Combine(typeof(SqlCall), Function, ResultType));
    }

    /// <summary>
    /// A vendor function by name: the only way inside the model to call what the portable set has not. The name
    /// is checked to be an identifier (optionally schema-qualified), so no text can come in through it.
    /// </summary>
    internal sealed class SqlNamedCall : SqlExpr
    {
        private static readonly Regex gName = new Regex(@"\A[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)?\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        public SqlNamedCall(string name, IEnumerable<SqlExpr> arguments, DbType? resultType = null, bool isAggregate = false)
        {
            if (name == null || !gName.IsMatch(name))
                throw new ArgumentException("A function name must be an identifier", nameof(name));
            Name = name;
            Arguments = Freeze(arguments ?? Array.Empty<SqlExpr>(), nameof(arguments));
            ResultType = resultType;
            IsAggregate = isAggregate;
        }

        public string Name { get; }
        public IReadOnlyList<SqlExpr> Arguments { get; }
        public DbType? ResultType { get; }
        public bool IsAggregate { get; }

        internal override DbType? DbType => ResultType;
        internal override bool HasAggregate => IsAggregate || base.HasAggregate;
        internal override IEnumerable<SqlExpr> Children => Arguments;

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            var arguments = Map(Arguments, map, ref changed);
            return changed ? new SqlNamedCall(Name, arguments, ResultType, IsAggregate) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlNamedCall c && string.Equals(c.Name, Name, StringComparison.OrdinalIgnoreCase) &&
            c.ResultType == ResultType && c.IsAggregate == IsAggregate && SameList(c.Arguments, Arguments);

        private protected override int HashNode() => SqlHash.Of(Arguments, SqlHash.Combine(typeof(SqlNamedCall), Name.ToUpperInvariant(), ResultType, IsAggregate));
    }

    /// <summary>A value extracted from a JSON column by a path. The path is checked when the node is created.</summary>
    internal sealed class SqlJsonValue : SqlExpr
    {
        public SqlJsonValue(SqlExpr column, string path, DbType valueType)
        {
            Column = Required(column, nameof(column));
            SqlDbLanguageSpecifics.ValidateJsonPath(path);
            Path = path;
            ValueType = valueType;
        }

        public SqlExpr Column { get; }
        public string Path { get; }
        public DbType ValueType { get; }

        internal override DbType? DbType => ValueType;

        internal override IEnumerable<SqlExpr> Children
        {
            get { yield return Column; }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr column = Map(Column, map, ref changed);
            return changed ? new SqlJsonValue(column, Path, ValueType) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlJsonValue j && j.Path == Path && j.ValueType == ValueType && Equals(j.Column, Column);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlJsonValue), Path, ValueType, Column);
    }

    /// <summary>
    /// A geometry function (<see cref="SqlGeoFunctionId"/>), rendered by the dialect from a
    /// <see cref="GeoFunctionRequest"/>: <see cref="A"/> and <see cref="B"/> are the geometry operands,
    /// <see cref="Parameter"/> is the WKB value of <see cref="SqlGeoFunctionId.FromWkb"/>.
    /// </summary>
    internal sealed class SqlGeoFunction : SqlExpr
    {
        public SqlGeoFunction(SqlGeoFunctionId function, SqlExpr a = null, SqlExpr b = null, SqlExpr parameter = null, int srid = 0, double tolerance = 0, DbType? resultType = null)
        {
            Function = function;
            A = a;
            B = b;
            Parameter = parameter;
            Srid = srid;
            Tolerance = tolerance;
            ResultType = resultType;
        }

        public SqlGeoFunctionId Function { get; }
        public SqlExpr A { get; }
        public SqlExpr B { get; }
        public SqlExpr Parameter { get; }
        public int Srid { get; }
        public double Tolerance { get; }
        public DbType? ResultType { get; }

        internal override DbType? DbType
        {
            get
            {
                if (ResultType != null)
                    return ResultType;
                switch (Function)
                {
                    case SqlGeoFunctionId.Distance:
                    case SqlGeoFunctionId.Area:
                    case SqlGeoFunctionId.Length:
                    case SqlGeoFunctionId.X:
                    case SqlGeoFunctionId.Y:
                        return System.Data.DbType.Double;
                    case SqlGeoFunctionId.Srid:
                        return System.Data.DbType.Int32;
                    case SqlGeoFunctionId.GeometryType:
                        return System.Data.DbType.String;
                    case SqlGeoFunctionId.AsBinary:
                        return System.Data.DbType.Binary;
                    default:
                        return System.Data.DbType.Object;
                }
            }
        }

        internal override IEnumerable<SqlExpr> Children
        {
            get
            {
                if (A != null)
                    yield return A;
                if (B != null)
                    yield return B;
                if (Parameter != null)
                    yield return Parameter;
            }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr a = Map(A, map, ref changed), b = Map(B, map, ref changed), parameter = Map(Parameter, map, ref changed);
            return changed ? new SqlGeoFunction(Function, a, b, parameter, Srid, Tolerance, ResultType) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlGeoFunction g && g.Function == Function && g.Srid == Srid && SameNumber(g.Tolerance, Tolerance) &&
            g.ResultType == ResultType && Equals(g.A, A) && Equals(g.B, B) && Equals(g.Parameter, Parameter);

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlGeoFunction), Function, Srid, Tolerance, ResultType, A, B, Parameter);
    }

    /// <summary>A geometry predicate (<see cref="SqlGeoPredicateId"/>), rendered by the dialect.</summary>
    internal sealed class SqlGeoPredicate : SqlExpr
    {
        public SqlGeoPredicate(SqlGeoPredicateId predicate, SqlExpr a, SqlExpr b, double distance = 0, double tolerance = 0)
        {
            Predicate = predicate;
            A = Required(a, nameof(a));
            B = Required(b, nameof(b));
            Distance = distance;
            Tolerance = tolerance;
        }

        public SqlGeoPredicateId Predicate { get; }
        public SqlExpr A { get; }
        public SqlExpr B { get; }
        public double Distance { get; }
        public double Tolerance { get; }

        internal override bool IsCondition => true;
        internal override DbType? DbType => System.Data.DbType.Boolean;

        internal override IEnumerable<SqlExpr> Children
        {
            get
            {
                yield return A;
                yield return B;
            }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr a = Map(A, map, ref changed), b = Map(B, map, ref changed);
            return changed ? new SqlGeoPredicate(Predicate, a, b, Distance, Tolerance) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlGeoPredicate g && g.Predicate == Predicate && SameNumber(g.Distance, Distance) && SameNumber(g.Tolerance, Tolerance) &&
            Equals(g.A, A) && Equals(g.B, B);

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlGeoPredicate), Predicate, Distance, Tolerance, A, B);
    }

    /// <summary>
    /// TRANSITIONAL (PLAN.md §1.4; removed in Phase 9): text written by a caller that has not moved to the model
    /// yet, placeholders and all. The generator writes it as is. It cannot be rebound to another source and
    /// nothing can look inside it.
    /// </summary>
    internal sealed class SqlTransitionalText : SqlExpr
    {
        /// <param name="text">The text.</param>
        /// <param name="dbType">Its type, when known.</param>
        /// <param name="isCondition">True for a condition.</param>
        /// <param name="isAggregate">True when it holds an aggregate.</param>
        /// <param name="verbatim">
        /// Never put in parentheses, wherever it stands: text the builders spliced into their SQL as is, so that the
        /// command means what it meant before (Phase 2 plan, step 1). Otherwise text that is not a plain name is
        /// put in parentheses where the precedence could need them.
        /// </param>
        public SqlTransitionalText(string text, DbType? dbType = null, bool isCondition = false, bool isAggregate = false, bool verbatim = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("The text is empty", nameof(text));
            Text = text;
            TextType = dbType;
            TextIsCondition = isCondition;
            TextIsAggregate = isAggregate;
            Verbatim = verbatim;
        }

        public string Text { get; }
        public DbType? TextType { get; }
        public bool TextIsCondition { get; }
        public bool TextIsAggregate { get; }
        public bool Verbatim { get; }

        internal override DbType? DbType => TextType;
        internal override bool IsCondition => TextIsCondition;
        internal override bool HasAggregate => TextIsAggregate;
        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlTransitionalText t && t.Text == Text && t.TextType == TextType && t.TextIsCondition == TextIsCondition &&
            t.TextIsAggregate == TextIsAggregate && t.Verbatim == Verbatim;

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlTransitionalText), Text, TextType, TextIsCondition, TextIsAggregate, Verbatim);
    }
}
