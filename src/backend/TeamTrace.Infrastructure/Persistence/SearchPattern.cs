namespace TeamTrace.Infrastructure.Persistence;

internal static class SearchPattern
{
    internal static string ContainsLiteral(string value) =>
        "%" + value.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
