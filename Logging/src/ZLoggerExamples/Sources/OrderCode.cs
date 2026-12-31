using System;
using System.Globalization;

namespace Mis.ZLoggerExamples;

public readonly record struct OrderCode(int Value) : ISpanFormattable, IUtf8SpanFormattable
{
    public bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
    {
        Span<char> prefix = "ORD-"u8.Length > 0 ? ['O', 'R', 'D', '-'] : [];
        if (destination.Length < prefix.Length)
        {
            charsWritten = 0;
            return false;
        }

        prefix.CopyTo(destination);
        if (!Value.TryFormat(destination[prefix.Length..], out int numWritten, format, provider))
        {
            charsWritten = 0;
            return false;
        }

        charsWritten = prefix.Length + numWritten;
        return true;
    }

    public bool TryFormat(
        Span<byte> utf8Destination,
        out int bytesWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
    {
        ReadOnlySpan<byte> prefix = "ORD-"u8;
        if (utf8Destination.Length < prefix.Length)
        {
            bytesWritten = 0;
            return false;
        }

        prefix.CopyTo(utf8Destination);
        if (!Value.TryFormat(utf8Destination[prefix.Length..], out int numWritten, format, provider))
        {
            bytesWritten = 0;
            return false;
        }

        bytesWritten = prefix.Length + numWritten;
        return true;
    }

    public string ToString(string? format, IFormatProvider? formatProvider)
        => $"ORD-{Value.ToString(format, formatProvider ?? CultureInfo.InvariantCulture)}";

    public override string ToString()
        => ToString(null, CultureInfo.InvariantCulture);
}
