using System;
using System.CodeDom;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;
using Gehtsoft.Tools2.Extensions;

#pragma warning disable S6966 // false positive: methods use sync/async branching pattern

namespace Gehtsoft.EF.FTS
{
    public static class FtsConnection
    {
        private const string ObjectIdParameterName = "objID";
        private static readonly Type[] gTypes = new Type[] { typeof(FtsWordEntity), typeof(FtsObjectEntity), typeof(FtsWord2ObjectEntity) };

        private static async ValueTask FtsCreateTablesCore(this SqlDbConnection connection, bool sync, CancellationToken? token)
        {
            foreach (Type t in gTypes.Reverse())
            {
                using (EntityQuery query = connection.GetDropEntityQuery(t))
                {
                    if (sync)
                        query.Execute();
                    else
                        await query.ExecuteAsync(token);
                }
            }

            foreach (Type t in gTypes)
            {
                using (EntityQuery query = connection.GetCreateEntityQuery(t))
                {
                    if (sync)
                        query.Execute();
                    else
                        await query.ExecuteAsync(token);
                }
            }
        }

        public static void FtsCreateTables(this SqlDbConnection connection)
            => connection.FtsCreateTablesCore(true, null).SyncOp();
        public static Task FtsCreateTablesAsync(this SqlDbConnection connection, CancellationToken? token = null)
            => connection.FtsCreateTablesCore(false, token).AsTask();

        public static void FtsDropTables(this SqlDbConnection connection)
        {
            foreach (Type t in gTypes.Reverse())
            {
                using (EntityQuery query = connection.GetDropEntityQuery(t))
                    query.Execute();
            }
        }
        public static async Task FtsDropTablesAsync(this SqlDbConnection connection, CancellationToken? token = null)
        {
            foreach (Type t in gTypes.Reverse())
            {
                using (EntityQuery query = connection.GetDropEntityQuery(t))
                    await query.ExecuteAsync(token);
            }
        }

        private static async ValueTask<bool> DoesFtsTableExistCore(this SqlDbConnection connection, bool sync, CancellationToken? token)
        {
            TableDescriptor[] schema;

            if (sync)
                schema = connection.Schema();
            else
                schema = await connection.SchemaAsync(token);

            bool f1, f2, f3;

            f1 = f2 = f3 = false;

            foreach (TableDescriptor table in schema)
            {
                if (string.Equals(table.Name, "fts_words", StringComparison.OrdinalIgnoreCase))
                    f1 = true;
                else if (string.Equals(table.Name, "fts_objects", StringComparison.OrdinalIgnoreCase))
                    f2 = true;
                else if (string.Equals(table.Name, "fts_words2objects", StringComparison.OrdinalIgnoreCase))
                    f3 = true;
            }

#pragma warning disable S2589 // false positive: Boolean expressions should not be gratuitous
            return f1 && f2 && f3;
#pragma warning restore S2589 
        }

        public static bool DoesFtsTableExist(this SqlDbConnection connection)
            => connection.DoesFtsTableExistCore(true, null).SyncResult();

        public static Task<bool> DoesFtsTableExistAsync(this SqlDbConnection connection, CancellationToken? token = null)
            => connection.DoesFtsTableExistCore(false, token).AsTask();

        private static async ValueTask<FtsObjectEntity> FtsFindOrCreateObjectCore(this SqlDbConnection connection, bool sync, string objectID, string objectType, string sorter, bool forceCreate, CancellationToken? token)
        {
            FtsObjectEntity entity;
            using (SelectEntitiesQuery query = connection.GetSelectEntitiesQuery(typeof(FtsObjectEntity)))
            {
                query.Where.And().PropertyOf(nameof(FtsObjectEntity.ObjectID)).Is(CmpOp.Eq).Value(objectID);
                query.Where.And().PropertyOf(nameof(FtsObjectEntity.ObjectType)).Is(CmpOp.Eq).Value(objectType);
                if (sync)
                    entity = query.ReadOne<FtsObjectEntity>();
                else
                    entity = await query.ReadOneAsync<FtsObjectEntity>(token);

                if (entity != null)
                    return entity;
            }

            if (!forceCreate)
                return null;

            entity = new FtsObjectEntity() { ObjectID = objectID, ObjectType = objectType, Sorter = sorter };
            using (ModifyEntityQuery query = connection.GetInsertEntityQuery(typeof(FtsObjectEntity)))
            {
                if (sync)
                    query.Execute(entity);
                else
                    await query.ExecuteAsync(entity, token);
                return entity;
            }
        }

        private static async ValueTask<FtsWordEntity> FtsFindOrCreateWordCore(this SqlDbConnection connection, bool sync, string word, CancellationToken? token)
        {
            word = word.ToUpper();
            FtsWordEntity entity;
            using (SelectEntitiesQuery query = connection.GetSelectEntitiesQuery(typeof(FtsWordEntity)))
            {
                query.Where.Add().Property(nameof(FtsWordEntity.Word)).Is(CmpOp.Eq).Value(word);
                if (sync)
                    entity = query.ReadOne<FtsWordEntity>();
                else
                    entity = await query.ReadOneAsync<FtsWordEntity>(token);
                if (entity != null)
                    return entity;
            }

            entity = new FtsWordEntity() { Word = word };
            using (ModifyEntityQuery query = connection.GetInsertEntityQuery(typeof(FtsWordEntity)))
            {
                if (sync)
                    query.Execute(entity);
                else
                    await query.ExecuteAsync(entity, token);
                return entity;
            }
        }

        public static void FtsSetObjectText(this SqlDbConnection connection, string type, string objectID, string text)
        {
            connection.FtsSetObjectText(type, objectID, objectID, text);
        }

        public static Task FtsSetObjectTextAsync(this SqlDbConnection connection, string type, string objectID, string text, CancellationToken? token = null)
        {
            return connection.FtsSetObjectTextAsync(type, objectID, objectID, text, token);
        }

        private static async ValueTask FtsSetObjectTextCore(this SqlDbConnection connection, bool sync, string type, string objectID, string sorter, string text, CancellationToken? token)
        {
            string[] words = StringExtensions.ParseToWords(text, false);
            FtsObjectEntity objectEntity;
            FtsWordEntity wordEntity;

            if (sync)
                objectEntity = connection.FtsFindOrCreateObjectCore(true, objectID, type, sorter, true, token).SyncResult();
            else
                objectEntity = await connection.FtsFindOrCreateObjectCore(false, objectID, type, sorter, true, token);

            DeleteEntityQueryBuilder builder = connection.FtsDeleteLinksBuilder();
            using (SqlDbQuery query = connection.GetQuery(builder.QueryBuilder))
            {
                query.BindParam(ObjectIdParameterName, objectEntity.ID);
                if (sync)
                    query.ExecuteNoData();
                else
                    await query.ExecuteNoDataAsync(token);
            }

            foreach (string word in words)
            {
                if (sync)
                    wordEntity = connection.FtsFindOrCreateWordCore(true, word, token).SyncResult();
                else
                    wordEntity = await connection.FtsFindOrCreateWordCore(false, word, token);

                FtsWord2ObjectEntity word2object = new FtsWord2ObjectEntity() { Object = objectEntity, Word = wordEntity };
                using (ModifyEntityQuery query = connection.GetInsertEntityQuery(typeof(FtsWord2ObjectEntity)))
                {
                    if (sync)
                        query.Execute(word2object);
                    else
                        await query.ExecuteAsync(word2object, token);
                }
            }
        }

        public static void FtsSetObjectText(this SqlDbConnection connection, string type, string objectID, string sorter, string text)
            => connection.FtsSetObjectTextCore(true, type, objectID, sorter, text, null).SyncOp();
        public static Task FtsSetObjectTextAsync(this SqlDbConnection connection, string type, string objectID, string sorter, string text, CancellationToken? token = null)
            => connection.FtsSetObjectTextCore(false, type, objectID, sorter, text, token).AsTask();

        // the delete of the links of an object to its words; the caller binds the object
        private static DeleteEntityQueryBuilder FtsDeleteLinksBuilder(this SqlDbConnection connection)
        {
            DeleteEntityQueryBuilder builder = connection.GetDeleteEntityQueryBuilder(typeof(FtsWord2ObjectEntity));
            TableDescriptor links = AllEntities.Inst[typeof(FtsWord2ObjectEntity)].TableDescriptor;
            builder.Where.ConditionBuilder.Property(links[nameof(FtsWord2ObjectEntity.Object)]).Is(CmpOp.Eq).Parameter(ObjectIdParameterName);
            return builder;
        }

        private static async ValueTask FtsDeleteObjectCore(this SqlDbConnection connection, bool sync, string type, string objectID, CancellationToken? token)
        {
            FtsObjectEntity entity;

            if (sync)
                entity = connection.FtsFindOrCreateObjectCore(true, objectID, type, null, false, token).ConfigureAwait(false).GetAwaiter().GetResult();
            else
                entity = await connection.FtsFindOrCreateObjectCore(false, objectID, type, null, false, token);

            if (entity != null)
            {
                DeleteEntityQueryBuilder builder = connection.FtsDeleteLinksBuilder();

                using (SqlDbQuery query = connection.GetQuery(builder))
                {
                    query.BindParam(ObjectIdParameterName, entity.ID);

                    if (sync)
                        query.ExecuteNoData();
                    else
                        await query.ExecuteNoDataAsync(token);
                }

                using (ModifyEntityQuery query = connection.GetDeleteEntityQuery(typeof(FtsObjectEntity)))
                {
                    if (sync)
                        query.Execute(entity);
                    else
                        await query.ExecuteAsync(entity, token);
                }
            }
        }

        public static void FtsDeleteObject(this SqlDbConnection connection, string type, string objectID)
            => FtsDeleteObjectCore(connection, true, type, objectID, null).SyncOp();

        public static Task FtsDeleteObjectAsync(this SqlDbConnection connection, string type, string objectID, CancellationToken? token = null)
            => FtsDeleteObjectCore(connection, false, type, objectID, token).AsTask();

        // Deletes the words no object refers to: DELETE FROM words WHERE NOT EXISTS (SELECT links of the word), one
        // statement on every dialect. MySQL refuses a delete whose subquery reads the table being deleted from (error
        // 1093); the correlated NOT EXISTS reads only the links, so it needs no separate path (Phase 7 step 2).
        private static async ValueTask FtsCleanupWordsCore(this SqlDbConnection connection, bool sync, CancellationToken? token)
        {
            TableDescriptor words = AllEntities.Inst[typeof(FtsWordEntity)].TableDescriptor;
            TableDescriptor words2objects = AllEntities.Inst[typeof(FtsWord2ObjectEntity)].TableDescriptor;

            DeleteQueryBuilder mainquery = connection.GetDeleteQueryBuilder(words);
            SqlExpr wordId = new SqlColumnRef(mainquery.Entities[0].TableSource, words[nameof(FtsWordEntity.ID)]);

            SelectQueryBuilder links = connection.GetSelectQueryBuilder(words2objects);
            links.AddToResultset(words2objects[nameof(FtsWord2ObjectEntity.ID)]);
            links.Where.AddCondition(LogOp.And,
                SqlExpr.Eq(links.Where.ColumnExpression(AggFn.None, null, words2objects[nameof(FtsWord2ObjectEntity.Word)]), wordId));

            mainquery.Where.AddCondition(LogOp.And, SqlExpr.NotExists(links));

            using (SqlDbQuery query = connection.GetQuery(mainquery))
            {
                if (sync)
                    query.ExecuteNoData();
                else
                    await query.ExecuteNoDataAsync(token);
            }
        }

        public static void FtsCleanupWords(this SqlDbConnection connection)
            => FtsCleanupWordsCore(connection, true, null).SyncOp();

        public static Task FtsCleanupWordsAsync(this SqlDbConnection connection, CancellationToken? token = null)
            => FtsCleanupWordsCore(connection, false, token).AsTask();

        internal static void FtsAddWhereToQuery(this SqlDbConnection connection, FtsSelectQueryBuilder builder, string[] words, bool allWords, string[] types)
        {
            TableDescriptor entityObjects = AllEntities.Inst[typeof(FtsObjectEntity)].TableDescriptor;
            TableDescriptor entityWords = AllEntities.Inst[typeof(FtsWordEntity)].TableDescriptor;
            TableDescriptor entityWords2Object = AllEntities.Inst[typeof(FtsWord2ObjectEntity)].TableDescriptor;
            if (words != null && words.Length > 0)
            {
                using (var bracket = builder.QueryBuilder.Where.AddGroup())
                {
                    foreach (string word in words)
                    {
                        SelectQueryBuilder subquery2 = connection.GetSelectQueryBuilder(entityWords);
                        subquery2.AddToResultset(entityWords[nameof(FtsWordEntity.ID)]);
                        subquery2.Where.Property(entityWords[nameof(FtsWordEntity.Word)]).Is(word.Contains("%") ? CmpOp.Like : CmpOp.Eq).Expression(SqlExpr.Value(word, DbType.String));

                        SelectQueryBuilder subquery1 = connection.GetSelectQueryBuilder(entityWords2Object);
                        subquery1.AddToResultset(entityWords2Object[nameof(FtsWord2ObjectEntity.Object)]);
                        subquery1.Where.Property(entityWords2Object[nameof(FtsWord2ObjectEntity.Word)]).Is(CmpOp.In).Query(subquery2);

                        (allWords ? builder.QueryBuilder.Where.And() : builder.QueryBuilder.Where.Or())
                            .Property(entityObjects[nameof(FtsObjectEntity.ID)])
                            .Is(CmpOp.In)
                            .Query(subquery1);
                    }
                }
            }

            if (types != null && types.Length > 0)
            {
                ConditionBuilder where = builder.QueryBuilder.Where;
                SqlExpr objectType = where.ColumnExpression(AggFn.None, null, entityObjects[nameof(FtsObjectEntity.ObjectType)]);
                if (types.Length > 1)
                    where.AddCondition(LogOp.And, SqlExpr.In(objectType, types.Select(type => SqlExpr.Value(type, DbType.String)).ToArray()));
                else
                    where.AddCondition(LogOp.And, SqlExpr.Eq(objectType, SqlExpr.Value(types[0], DbType.String)));
            }
        }

        public static FtsSelectQueryBuilder FtsBuildQuery(this SqlDbConnection connection, FtsSelectQueryBuilder.QueryType type, string text, bool useMask, bool allWords, string[] types, int limit, int skip)
        {
            FtsSelectQueryBuilder builder = new FtsSelectQueryBuilder(connection.GetLanguageSpecifics());
            TableDescriptor words = AllEntities.Inst[typeof(FtsObjectEntity)].TableDescriptor;
            builder.QueryBuilder = connection.GetSelectQueryBuilder(words);
            switch (type)
            {
                case FtsSelectQueryBuilder.QueryType.ObjectList:
                    builder.QueryBuilder.Distinct = true;
                    builder.QueryBuilder.AddToResultset(words[nameof(FtsObjectEntity.ID)]);
                    builder.QueryBuilder.AddToResultset(words[nameof(FtsObjectEntity.ObjectID)]);
                    builder.QueryBuilder.AddToResultset(words[nameof(FtsObjectEntity.ObjectType)]);
                    builder.QueryBuilder.AddToResultset(words[nameof(FtsObjectEntity.Sorter)]);
                    builder.QueryBuilder.AddOrderBy(words[nameof(FtsObjectEntity.ObjectType)]);
                    builder.QueryBuilder.AddOrderBy(words[nameof(FtsObjectEntity.Sorter)]);
                    builder.QueryBuilder.Limit = limit;
                    builder.QueryBuilder.Skip = skip;
                    break;
                case FtsSelectQueryBuilder.QueryType.ObjectIds:
                    builder.QueryBuilder.Distinct = true;
                    builder.QueryBuilder.AddToResultset(words[nameof(FtsObjectEntity.ObjectID)]);
                    builder.QueryBuilder.Limit = limit;
                    builder.QueryBuilder.Skip = skip;
                    break;
                case FtsSelectQueryBuilder.QueryType.ObjectIdsAsInt:
                    {
                        builder.QueryBuilder.Distinct = true;
                        SqlExpr objectId = builder.QueryBuilder.Where.ColumnExpression(AggFn.None, null, words[nameof(FtsObjectEntity.ObjectID)]);
                        builder.QueryBuilder.AddToResultset(SqlExpr.Function(SqlFunctionId.ToInteger, objectId), "id");
                        builder.QueryBuilder.Limit = limit;
                        builder.QueryBuilder.Skip = skip;
                    }
                    break;
                case FtsSelectQueryBuilder.QueryType.ObjectIdsAndTypes:
                    builder.QueryBuilder.Distinct = true;
                    builder.QueryBuilder.AddToResultset(words[nameof(FtsObjectEntity.ObjectID)]);
                    builder.QueryBuilder.AddToResultset(words[nameof(FtsObjectEntity.ObjectType)]);
                    builder.QueryBuilder.Limit = limit;
                    builder.QueryBuilder.Skip = skip;
                    break;
                case FtsSelectQueryBuilder.QueryType.Count:
                    builder.QueryBuilder.AddToResultset(AggFn.Count);
                    break;
            }
            FtsAddWhereToQuery(connection, builder, StringExtensions.ParseToWords(text.ToUpper(), useMask), allWords, types);
            return builder;
        }

        private static async ValueTask<int> FtsCountObjectsCore(this SqlDbConnection connection, bool sync, string text, bool allWords, string[] types, CancellationToken? token)
        {
            FtsSelectQueryBuilder builder = FtsBuildQuery(connection, FtsSelectQueryBuilder.QueryType.Count, text, true, allWords, types, 0, 0);
            using (SqlDbQuery query = connection.GetQuery(builder))
            {
                if (sync)
                {
                    query.ExecuteReader();
                    if (query.ReadNext())
                        return query.GetValue<int>(0);
                    return 0;
                }
                else
                {
                    await query.ExecuteReaderAsync(token);
                    if (await query.ReadNextAsync(token))
                        return query.GetValue<int>(0);
                    return 0;
                }
            }
        }

        public static int FtsCountObjects(this SqlDbConnection connection, string text, bool allWords = false, string[] types = null)
            => FtsCountObjectsCore(connection, true, text, allWords, types, null).SyncResult();

        public static Task<int> FtsCountObjectsAsync(this SqlDbConnection connection, string text, bool allWords = false, string[] types = null, CancellationToken? token = null)
            => FtsCountObjectsCore(connection, false, text, allWords, types, token).AsTask();

        private static async ValueTask<FtsObjectEntityCollection> FtsGetObjectsCore(this SqlDbConnection connection, bool sync, string text, bool allWords, string[] types, int limit, int skip, CancellationToken? token)
        {
            FtsSelectQueryBuilder builder = FtsBuildQuery(connection, FtsSelectQueryBuilder.QueryType.ObjectList, text, true, allWords, types, limit, skip);
            using (SqlDbQuery query = connection.GetQuery(builder))
            {
                if (sync)
                    query.ExecuteReader();
                else
                    await query.ExecuteReaderAsync(token);

                FtsObjectEntityCollection collection = new FtsObjectEntityCollection();
                SelectQueryResultBinder binder = new SelectQueryResultBinder(typeof(FtsObjectEntity));
                foreach (TableDescriptor.ColumnInfo ci in AllEntities.Inst[typeof(FtsObjectEntity)].TableDescriptor)
                    binder.AddBinding(-1, ci.Name, ci.PropertyAccessor, ci.PrimaryKey);

                if (sync)
                {
                    while (query.ReadNext())
                        collection.Add(binder.Read<FtsObjectEntity>(query));
                }
                else
                {
                    while (await query.ReadNextAsync(token))
                        collection.Add(binder.Read<FtsObjectEntity>(query));
                }

                return collection;
            }
        }

        public static FtsObjectEntityCollection FtsGetObjects(this SqlDbConnection connection, string text, bool allWords = false, string[] types = null, int limit = 0, int skip = 0)
            => connection.FtsGetObjectsCore(true, text, allWords, types, limit, skip, null).SyncResult();

        public static Task<FtsObjectEntityCollection> FtsGetObjectsAsync(this SqlDbConnection connection, string text, bool allWords = false, string[] types = null, int limit = 0, int skip = 0, CancellationToken? token = null)
            => connection.FtsGetObjectsCore(false, text, allWords, types, limit, skip, token).AsTask();

        private static async ValueTask<FtsWordEntityCollection> FtsGetWordsCore(this SqlDbConnection connection, bool sync, string mask, int limit, int skip, CancellationToken? token)
        {
            using (SelectEntitiesQuery query = connection.GetSelectEntitiesQuery(typeof(FtsWordEntity)))
            {
                if (mask != null)
                {
                    query.Where.Add().Property(nameof(FtsWordEntity.Word))
                        .Is(mask.Contains("%") ? CmpOp.Like : CmpOp.Eq)
                        .Value(mask.ToUpper());
                }

                query.Limit = limit;
                query.Skip = skip;
                query.AddOrderBy(nameof(FtsWordEntity.Word));

                if (sync)
                    return query.ReadAll<FtsWordEntityCollection, FtsWordEntity>();
                else
                    return await query.ReadAllAsync<FtsWordEntityCollection, FtsWordEntity>(null, token);
            }
        }

        public static FtsWordEntityCollection FtsGetWords(this SqlDbConnection connection, string mask, int limit, int skip)
            => connection.FtsGetWordsCore(true, mask, limit, skip, null).SyncResult();

        public static Task<FtsWordEntityCollection> FtsGetWordsAsync(this SqlDbConnection connection, string mask, int limit, int skip, CancellationToken? token = null)
            => connection.FtsGetWordsCore(false, mask, limit, skip, token).AsTask();
    }

    public class FtsSelectQueryBuilder : AQueryBuilder
    {
        public enum QueryType
        {
            ObjectList,
            ObjectIds,
            ObjectIdsAsInt,
            ObjectIdsAndTypes,
            Count,
        }

        public SelectQueryBuilder QueryBuilder { get; internal set; }

        public FtsSelectQueryBuilder(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        // the command of the select is the command of this builder: its values are bound by GetQuery
        public override void PrepareQuery()
        {
            QueryBuilder.PrepareQuery();
            TakeCompiled();
        }

        internal override void PrepareQuery(SqlCompileOptions options)
        {
            QueryBuilder.PrepareQuery(options);
            TakeCompiled();
        }

        private void TakeCompiled()
        {
            Compiled = QueryBuilder.Compiled;
            CompiledPrefix = QueryBuilder.CompiledPrefix;
        }

        public override string Query => QueryBuilder.Query;

        // embedded as the statement of its select, which is frozen with it
        internal override SqlQueryStatement EmbeddedStatement() => QueryBuilder.StatementToEmbed();
    }

    public static class FtsQueryExtension
    {
        public enum QueryType
        {
            AnyWordInclude,
            AllWordsInclude,
            AnyWordExclude,
            AllWordsExclude,
        }

        public static void AddFtsSearch(this EntityQueryConditionBuilder condition, string text, QueryType queryType, string ftsType, int? limit = null)
        {
            TableDescriptor.ColumnInfo primaryKey = condition.BaseQuery.EntityQueryBuilder.Descriptor.PrimaryKey;
            FtsSelectQueryBuilder.QueryType subqueryType;
            if (primaryKey.DbType == DbType.Int32)
                subqueryType = FtsSelectQueryBuilder.QueryType.ObjectIdsAsInt;
            else
                subqueryType = FtsSelectQueryBuilder.QueryType.ObjectIds;

            FtsSelectQueryBuilder subquery = condition.BaseQuery.Query.Connection.FtsBuildQuery(subqueryType, text,
                text.Contains("%"), queryType == QueryType.AllWordsExclude || queryType == QueryType.AllWordsInclude,
                new string[] { ftsType }, limit ?? 0, 0);

            if (!condition.BaseWhere.EntityInfoProvider.TryResolveColumn(primaryKey.ID, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity))
                throw new EfSqlException(EfExceptionCode.ColumnNotFound, primaryKey.ID);
            SqlExpr key = condition.BaseWhere.ConditionBuilder.ColumnExpression(AggFn.None, entity, column);
            bool include = queryType == QueryType.AnyWordInclude || queryType == QueryType.AllWordsInclude;
            condition.AddCondition(LogOp.And, include ? SqlExpr.In(key, subquery) : SqlExpr.NotIn(key, subquery));
        }
    }
}
