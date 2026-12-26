using Xunit;

namespace Neemle.OrmLite.Tests.ScalarConversion;

internal static partial class ScalarRaw
{
    internal const string Table = "scalar_probe_rows";

    internal const string Column = "probe_column";

    internal static T Of<T>(object? raw) => ScalarValue.To<T>(raw, Table, Column);

    internal static InvalidCastException Refused<T>(object raw) =>
        Assert.Throws<InvalidCastException>(() => Of<T>(raw));

    internal static OverflowException Overflowed<T>(object raw) =>
        Assert.Throws<OverflowException>(() => Of<T>(raw));
}
