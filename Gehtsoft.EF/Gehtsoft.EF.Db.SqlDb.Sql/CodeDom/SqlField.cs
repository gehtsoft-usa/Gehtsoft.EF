using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static Gehtsoft.EF.Db.SqlDb.Sql.CodeDom.Statement;

namespace Gehtsoft.EF.Db.SqlDb.Sql.CodeDom
{
    internal class SqlField : SqlBaseExpression
    {
        internal EntityDescriptor EntityDescriptor { get; private set; } = null;

        /// <summary>
        /// The item of FROM the field was resolved against (by its correlation name, or the first item that has the
        /// field): the source the field is a column of. Null when the field is not a column of an item.
        /// </summary>
        internal EntityEntry Entry { get; private set; }
        internal string Name { get; }
        internal string Prefix { get; }
        private ResultTypes mResultType = ResultTypes.Unknown;
        private string mFieldName = null;
        internal string FieldName
        {
            get
            {
                return mFieldName ?? Name;
            }
        }
        internal override ExpressionTypes ExpressionType
        {
            get
            {
                return ExpressionTypes.Field;
            }
        }
        internal override ResultTypes ResultType
        {
            get
            {
                return mResultType;
            }
        }

        /// <summary>
        /// Result type can be determined in semantic analizer only
        /// </summary>
        /// <param name="resultType"></param>
        internal virtual void SetResultType(ResultTypes resultType)
        {
            mResultType = resultType;
        }

        internal SqlField(Statement parentStatement, SqlParser.FieldContext fieldNode, string source)
        {
            if (fieldNode.IDENTIFIER().Length > 1)
            {
                Prefix = fieldNode.IDENTIFIER(0).GetText();
                Name = fieldNode.IDENTIFIER(1).GetText();
            }
            else
            {
                Name = fieldNode.IDENTIFIER(0).GetText();
            }
            ProcessField(parentStatement, Prefix, Name, out string error);
            if (error != null)
            {
                throw new SqlParserException(new SqlError(source,
                    fieldNode.Line(),
                    fieldNode.Col(),
                    error));
            }
        }
        private void ProcessField(Statement parentStatement, string prefix, string name, out string error)
        {
            error = null;
            Type fieldType = null;
            if (prefix != null)
            {
                if (!parentStatement.EntityEntrys.Exists(prefix))
                {
                    error = $"Not found entity '{prefix}'";
                    return;
                }
                EntityEntry entityEntry = parentStatement.EntityEntrys.Find(prefix);
                fieldType = parentStatement.CodeDomBuilder.TypeByName(entityEntry.EntityType, name);
                EntityDescriptor = entityEntry.EntityDescriptor;
                Entry = entityEntry;
            }
            else
            {
                foreach (EntityEntry entityEntry in parentStatement.EntityEntrys)
                {
                    fieldType = parentStatement.CodeDomBuilder.TypeByName(entityEntry.EntityType, name);
                    if (fieldType != null)
                    {
                        EntityDescriptor = entityEntry.EntityDescriptor;
                        Entry = entityEntry;
                        break;
                    }
                }
                if (fieldType == null && !parentStatement.IgnoreAlias)
                {
                    if (parentStatement.AliasEntrys.Exists(name))
                    {
                        AliasEntry aliasEntry = parentStatement.AliasEntrys.Find(name);
                        fieldType = aliasEntry.Expression.SystemType;
                        if (aliasEntry.Expression is SqlField aliasField)
                        {
                            EntityDescriptor = aliasField.EntityDescriptor;
                            Entry = aliasField.Entry;
                            mFieldName = aliasField.FieldName;
                        }
                    }
                }
            }
            if (fieldType == null)
            {
                error = $"Not found field '{name}' in entity";
                return;
            }

            mResultType = GetResultType(fieldType);
        }
    }
}
