using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Gehtsoft.EF.Utils
{
    public static class TypeConverter
    {
        public static object Convert(object value, Type type, IFormatProvider provider)
        {
            if (value == null)
            {
                if (type.IsValueType)
                    return Activator.CreateInstance(type);
                return null;
            }

            type = Nullable.GetUnderlyingType(type) ?? type;

            var valueType = value.GetType();
            if (valueType == type || type.IsInstanceOfType(value))
                return value;

            if (type.IsEnum)
            {
                if (valueType == typeof(short) ||
                    valueType == typeof(ushort) ||
                    valueType == typeof(int) ||
                    valueType == typeof(uint) ||
                    valueType == typeof(byte) ||
                    valueType == typeof(long) ||
                    valueType == typeof(ulong))
                    return Enum.ToObject(type, value);
                if (value is string s)
                    return Enum.Parse(type, s);
            }

            if (type == typeof(DateTime) && value is double d1)
                return DateTime.FromOADate(d1);
            else if (type == typeof(DateTime) && value is long l)
                return new DateTime(l, DateTimeKind.Unspecified);
            else if (type == typeof(double) && value is DateTime dt1)
                return dt1.ToOADate();
            else if (type == typeof(long) && value is DateTime dt2)
                return dt2.Ticks;
            else if (type == typeof(decimal) && value is double d2)
                return ToDecimal(d2);
            else if (type == typeof(decimal) && value is float f1)
                return ToDecimal(f1);

            return System.Convert.ChangeType(value, type, provider);
        }

        // The double/float-to-decimal cast (and Convert.ChangeType) is runtime-dependent: up to .NET 10
        // it rounds to 15 (float: 7) significant digits, from .NET 11 on it keeps the exact binary value,
        // so 4.56 becomes 4.5599999999999996092014953319. Values read from REAL/FLOAT columns into decimal
        // properties go through here, so round explicitly: every decimal of up to 15 (float: 7) significant
        // digits then comes back exactly as it was written, on any runtime.
        private static decimal ToDecimal(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new OverflowException(DECIMAL_OVERFLOW);
            return ParseDecimal(value.ToString("G15", CultureInfo.InvariantCulture));
        }

        private static decimal ToDecimal(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new OverflowException(DECIMAL_OVERFLOW);
            return ParseDecimal(value.ToString("G7", CultureInfo.InvariantCulture));
        }

        private const string DECIMAL_OVERFLOW = "Value was either too large or too small for a Decimal.";

        private static decimal ParseDecimal(string text)
        {
            // throws OverflowException beyond the decimal range, like the cast
            decimal result = decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

            // drop the trailing zeros the parse may keep (and the sign of a negative zero), as the cast does
            return result == 0m ? 0m : result / 1.0000000000000000000000000000m;
        }
    }
}
