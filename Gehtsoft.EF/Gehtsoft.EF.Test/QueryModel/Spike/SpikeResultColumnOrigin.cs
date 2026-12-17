using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Spike
{
    /// <summary>
    /// Spike A of Phase 0 (throw-away): result columns survive copying.
    /// </summary>
    /// <remarks>
    /// The question: lowering and rewrite passes return copies of a select, while a binder holds the result
    /// column objects of the original. Can the compiled ordinals be mapped back to the original objects through
    /// an origin link alone, without any pass knowing about the binder, and can columns added by the passes stay
    /// invisible to it?
    /// </remarks>
    public sealed class SpikeResultColumnOrigin : IClassFixture<SqlConnectionFixtureBase>
    {
        // ---- a minimal model: just enough for the question ----------------------------------------------

        private sealed class Source
        {
            public TableDescriptor Table { get; init; }
        }

        private abstract class Expr
        {
        }

        private sealed class Column : Expr
        {
            public Source Source { get; init; }
            public TableDescriptor.ColumnInfo Info { get; init; }
        }

        private sealed class Literal : Expr
        {
            public int Value { get; init; }
        }

        private sealed class ResultColumn
        {
            public Expr Expression { get; init; }
            // The column of the first statement this one was copied from; null in the first statement.
            public ResultColumn Origin { get; init; }
            // Added by a pass: has no column of the first statement behind it, and no reader sees it.
            public bool Added { get; init; }
            public ResultColumn Root => Added ? null : Origin ?? this;
        }

        private sealed class Join
        {
            public Source Source { get; init; }
            public Column Left { get; init; }
            public Column Right { get; init; }
        }

        private sealed class Select
        {
            public Source From { get; init; }
            public List<Join> Joins { get; init; } = new List<Join>();
            public List<ResultColumn> Columns { get; init; } = new List<ResultColumn>();

            // A copy: new result-column objects, each linked to the column of the first statement it copies.
            public Select Copy() => new Select
            {
                From = From,
                Joins = new List<Join>(Joins),
                Columns = Columns.Select(c => new ResultColumn { Expression = c.Expression, Origin = c.Root, Added = c.Added }).ToList(),
            };
        }

        // "Lowering": joins the tag table and puts its column first, as dynamic-property lowering would.
        private static Select Lower(Select select, TableDescriptor tags)
        {
            Select copy = select.Copy();
            var tag = new Source { Table = tags };
            copy.Joins.Add(new Join
            {
                Source = tag,
                Left = new Column { Source = tag, Info = tags[nameof(SpikeTag.Item)] },
                Right = new Column { Source = copy.From, Info = copy.From.Table.PrimaryKey },
            });
            copy.Columns.Insert(0, new ResultColumn { Expression = new Column { Source = tag, Info = tags[nameof(SpikeTag.Tag)] }, Added = true });
            return copy;
        }

        // "Rewrite": appends a hidden column, as a dialect paging rewrite would.
        private static Select Rewrite(Select select)
        {
            Select copy = select.Copy();
            copy.Columns.Add(new ResultColumn { Expression = new Literal { Value = 1 }, Added = true });
            return copy;
        }

        // Renders the select and returns, per ordinal, the original column it came from (null: added by a pass).
        private static (string Sql, ResultColumn[] Origins) Compile(Select select, SqlDbLanguageSpecifics specifics)
        {
            var aliases = new Dictionary<Source, string> { [select.From] = "t0" };
            foreach (Join join in select.Joins)
                aliases[join.Source] = "t" + aliases.Count;

            string Render(Expr e) => e switch
            {
                Column c => $"{aliases[c.Source]}.{c.Info.Name}",
                Literal l => l.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => throw new System.ArgumentException("unknown node"),
            };

            var sql = new StringBuilder("SELECT ");
            sql.Append(string.Join(", ", select.Columns.Select((c, i) => $"{Render(c.Expression)} AS c{i}")));
            string tableAlias = specifics.TableAliasInSelect;
            sql.Append($" FROM {select.From.Table.Name} {tableAlias} t0");
            foreach (Join join in select.Joins)
                sql.Append($" INNER JOIN {join.Source.Table.Name} {tableAlias} {aliases[join.Source]} ON {Render(join.Left)} = {Render(join.Right)}");
            sql.Append($" ORDER BY {Render(new Column { Source = select.From, Info = select.From.Table.PrimaryKey })}");

            ResultColumn[] origins = select.Columns.Select(c => c.Root).ToArray();
            return (sql.ToString(), origins);
        }

        private readonly SqlConnectionFixtureBase mFixture;

        public SpikeResultColumnOrigin(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames("+sqlite,+mssql");

        [Theory]
        [MemberData(nameof(Connections))]
        public void ResultColumnsSurviveCopying(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            SpikeSupport.Seed(connection);
            try
            {
                TableDescriptor items = AllEntities.Get<SpikeItem>().TableDescriptor;
                TableDescriptor tags = AllEntities.Get<SpikeTag>().TableDescriptor;

                // the original select, and the binder set up on its column objects
                var from = new Source { Table = items };
                var name = new ResultColumn { Expression = new Column { Source = from, Info = items[nameof(SpikeItem.Name)] } };
                var qty = new ResultColumn { Expression = new Column { Source = from, Info = items[nameof(SpikeItem.Qty)] } };
                var price = new ResultColumn { Expression = new Column { Source = from, Info = items[nameof(SpikeItem.Price)] } };
                var original = new Select { From = from, Columns = { name, qty, price } };
                var binding = new Dictionary<ResultColumn, string>
                {
                    [name] = nameof(SpikeItem.Name),
                    [qty] = nameof(SpikeItem.Qty),
                    [price] = nameof(SpikeItem.Price),
                };

                // two passes, each returning a copy; the original is untouched
                Select compiled = Rewrite(Lower(original, tags));
                original.Columns.Should().HaveCount(3, "the passes must not change their input");
                (string sql, ResultColumn[] origins) = Compile(compiled, connection.GetLanguageSpecifics());
                origins.Should().HaveCount(5);
                origins[0].Should().BeNull("the joined column was added by lowering");
                origins[4].Should().BeNull("the hidden column was added by the rewrite");

                // the binder gets ordinals only through the origin links
                var binder = new SelectQueryResultBinder(typeof(SpikeItem));
                for (int i = 0; i < origins.Length; i++)
                    if (origins[i] != null)
                        binder.AddBinding(i, binding[origins[i]]);

                var read = new List<SpikeItem>();
                using (SqlDbQuery query = connection.GetQuery(sql, true))
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                    {
                        var item = new SpikeItem();
                        binder.Read(query, item);
                        read.Add(item);
                    }
                }

                read.Select(i => (i.Name, i.Qty, i.Price)).Should().Equal(SpikeSupport.Items.Select(i => (i.Name, i.Qty, i.Price)));
            }
            finally
            {
                SpikeSupport.Drop(connection);
            }
        }
    }
}
