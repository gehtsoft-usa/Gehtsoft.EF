using System.Globalization;
using AwesomeAssertions;
using Gehtsoft.EF.Entities;
using Xunit;

namespace Gehtsoft.EF.Test.Entity.Tools
{
    /// <summary>
    /// Table and column names must not depend on the culture of the machine. Under tr-TR the culture
    /// aware ToLower turns "I" into the dotless "ı" and ToUpper turns "i" into the dotted "İ".
    /// </summary>
    public class EntityNameConvertorCultureTest
    {
        [Theory]
        [InlineData("ID", EntityNamingPolicy.LowerCase, "id")]
        [InlineData("ID", EntityNamingPolicy.BackwardCompatibility, "id")]
        [InlineData("id", EntityNamingPolicy.UpperCase, "ID")]
        [InlineData("Id", EntityNamingPolicy.LowerFirstCharacter, "id")]
        [InlineData("id", EntityNamingPolicy.UpperFirstCharacter, "Id")]
        [InlineData("InvoiceID", EntityNamingPolicy.LowerCaseWithUnderscores, "invoice_id")]
        [InlineData("invoiceId", EntityNamingPolicy.UpperCaseWithUnderscopes, "INVOICE_ID")]
        public void ConvertName_DoesNotDependOnCulture(string name, EntityNamingPolicy policy, string expected)
        {
            var saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
                EntityNameConvertor.ConvertName(name, policy).Should().Be(expected);
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        [Fact]
        public void ConvertTableName_DoesNotDependOnCulture()
        {
            var saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
                // The plural rule reads the last letters (I becomes the dotless i under tr-TR) and lower-cases the result.
                EntityNameConvertor.ConvertTableName("Taxi", EntityNamingPolicy.LowerCase).Should().Be("taxis");
                EntityNameConvertor.ConvertTableName("CITY", EntityNamingPolicy.LowerCase).Should().Be("cities");
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }
    }
}
