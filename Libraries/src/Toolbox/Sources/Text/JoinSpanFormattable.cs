using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mis.Text;

public static class CharJoin
{
    public static CharArrayJoinFormatter<T> Join<T>(T[]? items, string separator = ", ")
        where T : ISpanFormattable
        => new(items, separator);

    public static CharArrayStringJoinFormatter Join(string?[]? items, string separator = ", ")
        => new(items, separator);

    public static CharListJoinFormatter<T> Join<T>(List<T>? items, string separator = ", ")
        where T : ISpanFormattable
        => new(items, separator);

    public static CharJoinFormatter<T> Join<T>(IEnumerable<T>? items, string separator = ", ")
        where T : ISpanFormattable?
        => new(items, separator);

    public static ObjectJoinFormatter JoinObjects(IEnumerable<object?>? items, string separator = ", ")
        => new(items, separator);
}

internal static class CharJoinFormatHelper
{
    internal readonly ref struct FormatContext(ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        public ReadOnlySpan<char> Format { get; } = format;
        public IFormatProvider? Provider { get; } = provider;
    }

    internal delegate bool TryWriteItem<T, in TState>(
        T item,
        Span<char> destination,
        ref int totalWritten,
        TState state,
        out int charsWritten)
        where TState : allows ref struct;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool CompleteWrite(int totalWritten, out int charsWritten)
    {
        charsWritten = totalWritten;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryWriteSeparator(
        Span<char> destination,
        ReadOnlySpan<char> separator,
        ref int totalWritten,
        out int charsWritten)
    {
        charsWritten = 0;
        if (!separator.TryCopyTo(destination.Slice(totalWritten)))
            return false;

        totalWritten += separator.Length;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryWriteFormattableElement<T>(
        T item,
        Span<char> destination,
        FormatContext context,
        ref int totalWritten,
        out int charsWritten)
        where T : ISpanFormattable
    {
        charsWritten = 0;
        if (!item.TryFormat(destination.Slice(totalWritten), out int written, context.Format, context.Provider))
            return false;

        totalWritten += written;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryWriteNullableFormattableElement(
        ISpanFormattable? item,
        Span<char> destination,
        FormatContext context,
        ref int totalWritten,
        out int charsWritten)
    {
        charsWritten = 0;
        if (item is null)
            return true;

        if (!item.TryFormat(destination.Slice(totalWritten), out int written, context.Format, context.Provider))
            return false;

        totalWritten += written;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryWriteStringElement(
        string? item,
        Span<char> destination,
        ref int totalWritten,
        out int charsWritten)
    {
        charsWritten = 0;
        ReadOnlySpan<char> span = item.AsSpan();
        if (!span.TryCopyTo(destination.Slice(totalWritten)))
            return false;

        totalWritten += span.Length;
        return true;
    }

    internal static bool TryWriteObjectElement(
        object? item,
        Span<char> destination,
        FormatContext context,
        ref int totalWritten,
        out int charsWritten)
    {
        charsWritten = 0;
        if (item is null)
            return true;

        Span<char> slice = destination.Slice(totalWritten);
        if (item is ISpanFormattable formattable)
        {
            if (!formattable.TryFormat(slice, out int written, context.Format, context.Provider))
                return false;

            totalWritten += written;
            return true;
        }

        string? text = item.ToString();
        if (string.IsNullOrEmpty(text))
            return true;

        if (!text.AsSpan().TryCopyTo(slice))
            return false;

        totalWritten += text.Length;
        return true;
    }

    internal static bool TryWriteSpan<T, TState>(
        ReadOnlySpan<T> items,
        ReadOnlySpan<char> separator,
        Span<char> destination,
        out int charsWritten,
        TState state,
        TryWriteItem<T, TState> writeItem)
        where TState : allows ref struct
    {
        charsWritten = 0;
        if (items.IsEmpty)
            return true;

        int totalWritten = 0;
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0 && !TryWriteSeparator(destination, separator, ref totalWritten, out charsWritten))
                return false;

            if (!writeItem(items[i], destination, ref totalWritten, state, out charsWritten))
                return false;
        }

        return CompleteWrite(totalWritten, out charsWritten);
    }

    internal static bool TryWriteEnumerable<T, TState>(
        IEnumerable<T> items,
        ReadOnlySpan<char> separator,
        Span<char> destination,
        out int charsWritten,
        TState state,
        TryWriteItem<T, TState> writeItem)
        where TState : allows ref struct
    {
        charsWritten = 0;
        int totalWritten = 0;
        bool isFirst = true;

        foreach (T item in items)
        {
            if (!isFirst && !TryWriteSeparator(destination, separator, ref totalWritten, out charsWritten))
                return false;

            if (!writeItem(item, destination, ref totalWritten, state, out charsWritten))
                return false;

            isFirst = false;
        }

        return CompleteWrite(totalWritten, out charsWritten);
    }
}

internal static class CharJoinPoolHelper
{
    private const int MaxInitialBufferSize = 4096;

    internal static int EstimateInitialBufferSize(int itemCount, int separatorLength)
    {
        long estimatedLength = (long)itemCount * 8 + (long)separatorLength * Math.Max(0, itemCount - 1);
        return (int)Math.Min(MaxInitialBufferSize, estimatedLength);
    }

    internal static string DecodeFromPool<TState>(
        int estimatedLength,
        TState state,
        Func<TState, char[], int, (bool Ok, int CharsWritten)> tryFormat)
    {
        int bufferSize = Math.Max(64, estimatedLength);
        char[] rented = ArrayPool<char>.Shared.Rent(bufferSize);
        try
        {
            while (true)
            {
                var (ok, charsWritten) = tryFormat(state, rented, bufferSize);
                if (ok)
                    return new string(rented.AsSpan(0, charsWritten));

                if (bufferSize > 16 * 1024 * 1024)
                    throw new FormatException("The joined value exceeds the supported formatting buffer size.");

                int nextSize = checked(bufferSize * 2);
                char[] bigger = ArrayPool<char>.Shared.Rent(nextSize);
                ArrayPool<char>.Shared.Return(rented);
                rented = bigger;
                bufferSize = nextSize;
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented);
        }
    }
}

public readonly struct CharArrayJoinFormatter<T> : ISpanFormattable
    where T : ISpanFormattable
{
    private readonly T[] items;
    private readonly string separator;

    public CharArrayJoinFormatter(T[]? items, string separator = ", ")
    {
        this.items = items ?? Array.Empty<T>();
        this.separator = separator ?? string.Empty;
    }

    public bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => CharJoinFormatHelper.TryWriteSpan(
            items.AsSpan(),
            separator.AsSpan(),
            destination,
            out charsWritten,
            new CharJoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => CharJoinFormatHelper.TryWriteFormattableElement(item, dest, ctx, ref total, out written));

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        if (items.Length == 0)
            return string.Empty;

        int estimatedLength = CharJoinPoolHelper.EstimateInitialBufferSize(items.Length, separator.Length);
        var state = (Formatter: this, Format: format, Provider: formatProvider);
        return CharJoinPoolHelper.DecodeFromPool(
            estimatedLength,
            state,
            static (s, buf, size) =>
            {
                bool ok = s.Formatter.TryFormat(buf.AsSpan(0, size), out int written, s.Format.AsSpan(), s.Provider);
                return (ok, written);
            });
    }
}

public readonly struct CharArrayStringJoinFormatter : ISpanFormattable
{
    private readonly string?[]? items;
    private readonly string separator;

    public CharArrayStringJoinFormatter(string?[]? items, string separator = ", ")
    {
        this.items = items;
        this.separator = separator ?? string.Empty;
    }

    public bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => CharJoinFormatHelper.TryWriteSpan(
            items.AsSpan(),
            separator.AsSpan(),
            destination,
            out charsWritten,
            0,
            static (item, dest, ref total, _, out written)
                => CharJoinFormatHelper.TryWriteStringElement(item, dest, ref total, out written));

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        if (items is null || items.Length == 0)
            return string.Empty;

        int estimatedLength = CharJoinPoolHelper.EstimateInitialBufferSize(items.Length, separator.Length);
        var state = (Formatter: this, Format: format, Provider: formatProvider);
        return CharJoinPoolHelper.DecodeFromPool(
            estimatedLength,
            state,
            static (s, buf, size) =>
            {
                bool ok = s.Formatter.TryFormat(buf.AsSpan(0, size), out int written, s.Format.AsSpan(), s.Provider);
                return (ok, written);
            });
    }
}

public readonly struct CharListJoinFormatter<T> : ISpanFormattable
    where T : ISpanFormattable
{
    private readonly List<T>? items;
    private readonly string separator;

    public CharListJoinFormatter(List<T>? items, string separator = ", ")
    {
        this.items = items;
        this.separator = separator ?? string.Empty;
    }

    public bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
    {
        ReadOnlySpan<T> span = items is null ? default : CollectionsMarshal.AsSpan(items);
        return CharJoinFormatHelper.TryWriteSpan(
            span,
            separator.AsSpan(),
            destination,
            out charsWritten,
            new CharJoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => CharJoinFormatHelper.TryWriteFormattableElement(item, dest, ctx, ref total, out written));
    }

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        if (items is null || items.Count == 0)
            return string.Empty;

        int estimatedLength = CharJoinPoolHelper.EstimateInitialBufferSize(items.Count, separator.Length);
        var state = (Formatter: this, Format: format, Provider: formatProvider);
        return CharJoinPoolHelper.DecodeFromPool(
            estimatedLength,
            state,
            static (s, buf, size) =>
            {
                bool ok = s.Formatter.TryFormat(buf.AsSpan(0, size), out int written, s.Format.AsSpan(), s.Provider);
                return (ok, written);
            });
    }
}

public readonly struct CharJoinFormatter<T> : ISpanFormattable
    where T : ISpanFormattable?
{
    private readonly IEnumerable<T?> items;
    private readonly string separator;

    public CharJoinFormatter(IEnumerable<T?>? items, string separator = ", ")
    {
        this.items = items ?? Array.Empty<T?>();
        this.separator = separator ?? string.Empty;
    }

    public bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => CharJoinFormatHelper.TryWriteEnumerable(
            items,
            separator.AsSpan(),
            destination,
            out charsWritten,
            new CharJoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => CharJoinFormatHelper.TryWriteNullableFormattableElement(item, dest, ctx, ref total, out written));

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        T?[] materialized = items.ToArray();
        if (materialized.Length == 0)
            return string.Empty;

        int estimatedLength = CharJoinPoolHelper.EstimateInitialBufferSize(materialized.Length, separator.Length);
        var state = (Items: materialized, Separator: separator, Format: format, Provider: formatProvider);
        return CharJoinPoolHelper.DecodeFromPool(
            estimatedLength,
            state,
            static (s, buf, size) =>
            {
                bool ok = CharJoinFormatHelper.TryWriteSpan(
                    s.Items.AsSpan(),
                    s.Separator.AsSpan(),
                    buf.AsSpan(0, size),
                    out int written,
                    new CharJoinFormatHelper.FormatContext(s.Format.AsSpan(), s.Provider),
                    static (item, dest, ref total, ctx, out itemWritten)
                        => CharJoinFormatHelper.TryWriteNullableFormattableElement(item, dest, ctx, ref total, out itemWritten));
                return (ok, written);
            });
    }
}

public readonly struct ObjectJoinFormatter : ISpanFormattable
{
    private readonly IEnumerable<object?> items;
    private readonly string separator;

    public ObjectJoinFormatter(IEnumerable<object?>? items, string separator = ", ")
    {
        this.items = items ?? Array.Empty<object?>();
        this.separator = separator ?? string.Empty;
    }

    public bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => CharJoinFormatHelper.TryWriteEnumerable(
            items,
            separator.AsSpan(),
            destination,
            out charsWritten,
            new CharJoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => CharJoinFormatHelper.TryWriteObjectElement(item, dest, ctx, ref total, out written));

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        object?[] materialized = items.ToArray();
        if (materialized.Length == 0)
            return string.Empty;

        int estimatedLength = CharJoinPoolHelper.EstimateInitialBufferSize(materialized.Length, separator.Length);
        var state = (Items: materialized, Separator: separator, Format: format, Provider: formatProvider);
        return CharJoinPoolHelper.DecodeFromPool(
            estimatedLength,
            state,
            static (s, buf, size) =>
            {
                bool ok = CharJoinFormatHelper.TryWriteSpan(
                    s.Items.AsSpan(),
                    s.Separator.AsSpan(),
                    buf.AsSpan(0, size),
                    out int written,
                    new CharJoinFormatHelper.FormatContext(s.Format.AsSpan(), s.Provider),
                    static (item, dest, ref total, ctx, out itemWritten)
                        => CharJoinFormatHelper.TryWriteObjectElement(item, dest, ctx, ref total, out itemWritten));
                return (ok, written);
            });
    }
}
