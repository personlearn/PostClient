using System.Text.RegularExpressions;

namespace PostClient.Core;

public static partial class VariableReference
{
    private const string Reference = @"\{[A-Za-z_][A-Za-z0-9_.-]{0,63}\}";

    [GeneratedRegex(@"\A" + Reference + @"\z")]
    private static partial Regex PlainReference();

    [GeneratedRegex(@"\A(?:(?:Bearer|Basic|Token)[ \t]+)?" + Reference + @"\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderReference();

    public static bool IsReference(string? value) => value is not null && PlainReference().IsMatch(value);

    public static string MaskValue(string? value) => IsReference(value) ? value! : "<redacted>";

    public static string MaskHeader(string value) => HeaderReference().IsMatch(value) ? value : "<redacted>";
}
