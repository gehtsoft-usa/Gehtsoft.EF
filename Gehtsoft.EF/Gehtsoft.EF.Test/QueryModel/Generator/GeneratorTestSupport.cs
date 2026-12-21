using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Northwind;
using Gehtsoft.EF.Test.Utils.DummyDb;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    internal static class GeneratorTestSupport
    {
        public static readonly TableDescriptor Products = AllEntities.Get<Product>().TableDescriptor;
        public static readonly TableDescriptor Categories = AllEntities.Get<Category>().TableDescriptor;

        public static TableDescriptor.ColumnInfo Price => Products[nameof(Product.UnitPrice)];
        public static TableDescriptor.ColumnInfo ProductName => Products[nameof(Product.ProductName)];
        public static TableDescriptor.ColumnInfo ProductCategory => Products[nameof(Product.Category)];
        public static TableDescriptor.ColumnInfo Discontinued => Products[nameof(Product.Discontinued)];
        public static TableDescriptor.ColumnInfo CategoryId => Categories.PrimaryKey;
        public static TableDescriptor.ColumnInfo CategoryName => Categories[nameof(Category.CategoryName)];

        /// <summary>The default options: the generator's own names (the only naming since Phase 9 step 3).</summary>
        public static readonly SqlCompileOptions Own = new SqlCompileOptions();

        /// <summary>The standard generator: the dialect of DummySqlConnection is Sql92LanguageSpecifics.</summary>
        public static SqlGenerator Standard
        {
            get
            {
                using var connection = new DummySqlConnection();
                return connection.GetLanguageSpecifics().Generator;
            }
        }

        public static CompiledCommand CompileOwn(SqlStatement statement) => Standard.Compile(statement, Own);

        public static string TextOwn(SqlStatement statement) => CompileOwn(statement).Text;
    }
}
