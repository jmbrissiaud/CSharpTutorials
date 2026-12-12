using System;
using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;

namespace Mis.Text;

public static class Utf8Join
{
    public static Utf8ArrayJoinFormatter<T> Join<T>(T[] items, string separator = ", ")
        where T : IUtf8SpanFormattable
        => new(items, separator);

    public static Utf8SpanJoinFormatter<T> Join<T>(ReadOnlySpan<T> items, ReadOnlySpan<byte> separator)
        where T : IUtf8SpanFormattable
        => new(items, separator);

    public static Utf8JoinFormatter<T> Join<T>(IEnumerable<T>? items, string separator = ", ")
        where T : IUtf8SpanFormattable?
        => new(items, separator);

    public static Utf8ObjectJoinFormatter Join(IEnumerable<object?> items, string separator = ", ")
        => new(items, separator);

    public static Utf8ListJoinFormatter<T> Join<T>(List<T> items, string separator = ", ")
        where T : IUtf8SpanFormattable
        => new(items, separator);
}

internal static class Utf8JoinFormatHelper
{
    internal readonly ref struct FormatContext(ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        public ReadOnlySpan<char> Format { get; } = format;
        public IFormatProvider? Provider { get; } = provider;
    }

    internal delegate bool TryWriteItem<in T, in TState>(
        T item,
        Span<byte> destination,
        ref int totalWritten,
        TState state,
        out int bytesWritten)
        where TState : allows ref struct;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool CompleteWrite(int totalWritten, out int bytesWritten)
    {
        bytesWritten = totalWritten;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryWriteSeparator(
        Span<byte> destination,
        ReadOnlySpan<byte> separator,
        ref int totalWritten,
        out int bytesWritten)
    {
        bytesWritten = 0;
        if (destination.Length - totalWritten < separator.Length)
            return false;

        separator.CopyTo(destination.Slice(totalWritten));
        totalWritten += separator.Length;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryWriteFormattableElement<T>(
        T item,
        Span<byte> destination,
        FormatContext context,
        ref int totalWritten,
        out int bytesWritten)
        where T : IUtf8SpanFormattable
    {
        bytesWritten = 0;
        if (!item.TryFormat(destination.Slice(totalWritten), out int written, context.Format, context.Provider))
            return false;

        totalWritten += written;
        return true;
    }

    internal static bool TryWriteObjectElement(
        object? item,
        Span<byte> destination,
        FormatContext context,
        ref int totalWritten,
        out int bytesWritten)
    {
        bytesWritten = 0;
        if (item is null)
            return true;

        Span<byte> slice = destination.Slice(totalWritten);
        if (item is IUtf8SpanFormattable utf8Formattable)
        {
            if (!utf8Formattable.TryFormat(slice, out int written, context.Format, context.Provider))
                return false;

            totalWritten += written;
            return true;
        }

        if (TryFormatFallback(item, slice, out int fallbackWritten))
        {
            totalWritten += fallbackWritten;
            return true;
        }

        string? text = item.ToString();
        if (string.IsNullOrEmpty(text))
            return true;

        if (OperationStatus.Done != Utf8.FromUtf16(text.AsSpan(), slice, out _, out int utf8Written))
            return false;

        totalWritten += utf8Written;
        return true;
    }

    private static bool TryFormatFallback(object item, Span<byte> dest, out int written)
    {
        switch (item)
        {
            case int i:
                return Utf8Formatter.TryFormat(i, dest, out written);
            case bool b:
                return Utf8Formatter.TryFormat(b, dest, out written);
            default:
                written = 0;
                return false;
        }
    }

    internal static bool TryWriteSpan<T, TState>(
        ReadOnlySpan<T> items,
        ReadOnlySpan<byte> separator,
        Span<byte> destination,
        out int bytesWritten,
        TState state,
        TryWriteItem<T, TState> writeItem)
        where TState : allows ref struct
    {
        bytesWritten = 0;
        if (items.IsEmpty)
            return true;

        int totalWritten = 0;
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0 && !TryWriteSeparator(destination, separator, ref totalWritten, out bytesWritten))
                return false;

            if (!writeItem(items[i], destination, ref totalWritten, state, out bytesWritten))
                return false;
        }

        return CompleteWrite(totalWritten, out bytesWritten);
    }

    internal static bool TryWriteEnumerable<T, TState>(
        IEnumerable<T> items,
        ReadOnlySpan<byte> separator,
        Span<byte> destination,
        out int bytesWritten,
        TState state,
        TryWriteItem<T, TState> writeItem)
        where TState : allows ref struct
    {
        bytesWritten = 0;
        int totalWritten = 0;
        bool isFirst = true;

        foreach (T item in items)
        {
            if (!isFirst && !TryWriteSeparator(destination, separator, ref totalWritten, out bytesWritten))
                return false;

            if (!writeItem(item, destination, ref totalWritten, state, out bytesWritten))
                return false;

            isFirst = false;
        }

        return CompleteWrite(totalWritten, out bytesWritten);
    }
}

internal static class Utf8JoinPoolHelper
{
    internal static string DecodeFromPool<TState>(
        int estimatedLength,
        TState state,
        Func<TState, byte[], int, (bool Ok, int BytesWritten)> tryFormat)
    {
        int bufferSize = Math.Max(64, estimatedLength);
        byte[] rented = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            while (true)
            {
                var (ok, bytesWritten) = tryFormat(state, rented, bufferSize);
                if (ok)
                    return Encoding.UTF8.GetString(rented.AsSpan(0, bytesWritten));

                if (bufferSize > 16 * 1024 * 1024)
                    throw new FormatException("The joined UTF-8 value exceeds the supported formatting buffer size.");

                int nextSize = checked(bufferSize * 2);
                byte[] bigger = ArrayPool<byte>.Shared.Rent(nextSize);
                ArrayPool<byte>.Shared.Return(rented);
                rented = bigger;
                bufferSize = nextSize;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}

public readonly struct Utf8JoinFormatter<T> : IUtf8SpanFormattable
    where T : IUtf8SpanFormattable?
{
    private readonly IEnumerable<T?> items;
    private readonly byte[] separatorBytes;
    private readonly string separatorStr;

    public Utf8JoinFormatter(IEnumerable<T?>? items, string separator = ", ")
    {
        this.items = items ?? Array.Empty<T?>();
        separatorStr = separator ?? string.Empty;
        separatorBytes = Encoding.UTF8.GetBytes(separatorStr);
    }

    public bool TryFormat(
        Span<byte> utf8Destination,
        out int bytesWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => Utf8JoinFormatHelper.TryWriteEnumerable(
            items,
            separatorBytes,
            utf8Destination,
            out bytesWritten,
            new Utf8JoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written) =>
            {
                if (item is null)
                {
                    written = 0;
                    return true;
                }

                if (!item.TryFormat(dest.Slice(total), out int itemWritten, ctx.Format, ctx.Provider))
                {
                    written = 0;
                    return false;
                }

                total += itemWritten;
                written = 0;
                return true;
            });

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        var state = (Formatter: this, Format: format, Provider: formatProvider);
        return Utf8JoinPoolHelper.DecodeFromPool(
            64,
            state,
            static (s, buf, size) =>
            {
                bool ok = s.Formatter.TryFormat(buf.AsSpan(0, size), out int written, s.Format.AsSpan(), s.Provider);
                return (ok, written);
            });
    }
}

public readonly ref struct Utf8SpanJoinFormatter<T>
    where T : IUtf8SpanFormattable
{
    private readonly ReadOnlySpan<T> items;
    private readonly ReadOnlySpan<byte> sep;

    public Utf8SpanJoinFormatter(ReadOnlySpan<T> items, ReadOnlySpan<byte> separator)
    {
        this.items = items;
        sep = separator;
    }

    public bool TryFormat(
        Span<byte> utf8Destination,
        out int bytesWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => Utf8JoinFormatHelper.TryWriteSpan(
            items,
            sep,
            utf8Destination,
            out bytesWritten,
            new Utf8JoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => Utf8JoinFormatHelper.TryWriteFormattableElement(item, dest, ctx, ref total, out written));

    public override string ToString()
    {
        if (items.IsEmpty)
            return string.Empty;

        int estimated = items.Length * 8 + sep.Length * Math.Max(0, items.Length - 1);
        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Max(64, estimated));
        try
        {
            int bufferSize = rented.Length;
            while (true)
            {
                if (TryFormat(rented.AsSpan(0, bufferSize), out int bytesWritten, default, null))
                    return Encoding.UTF8.GetString(rented.AsSpan(0, bytesWritten));

                if (bufferSize > 16 * 1024 * 1024)
                    throw new FormatException("The joined UTF-8 value exceeds the supported formatting buffer size.");

                int nextSize = checked(bufferSize * 2);
                byte[] bigger = ArrayPool<byte>.Shared.Rent(nextSize);
                ArrayPool<byte>.Shared.Return(rented);
                rented = bigger;
                bufferSize = nextSize;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}

public readonly struct Utf8ArrayJoinFormatter<T> : IUtf8SpanFormattable
    where T : IUtf8SpanFormattable
{
    private readonly T[] items;
    private readonly byte[] sep;

    public Utf8ArrayJoinFormatter(T[] items, string separator = ", ")
    {
        this.items = items;
        sep = Encoding.UTF8.GetBytes(separator ?? string.Empty);
    }

    public Utf8ArrayJoinFormatter(T[] items, byte[] separator)
    {
        this.items = items;
        sep = separator ?? Array.Empty<byte>();
    }

    public bool TryFormat(
        Span<byte> utf8Destination,
        out int bytesWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => Utf8JoinFormatHelper.TryWriteSpan(
            items.AsSpan(),
            sep,
            utf8Destination,
            out bytesWritten,
            new Utf8JoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => Utf8JoinFormatHelper.TryWriteFormattableElement(item, dest, ctx, ref total, out written));

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        if (items is null || items.Length == 0)
            return string.Empty;

        int estimated = items.Length * 8 + sep.Length * Math.Max(0, items.Length - 1);
        var state = (Formatter: this, Format: format, Provider: formatProvider);

        return Utf8JoinPoolHelper.DecodeFromPool(
            estimated,
            state,
            static (s, buf, size) =>
            {
                bool ok = s.Formatter.TryFormat(buf.AsSpan(0, size), out int written, s.Format.AsSpan(), s.Provider);
                return (ok, written);
            });
    }
}

public readonly struct Utf8ObjectJoinFormatter : IUtf8SpanFormattable
{
    private readonly IEnumerable<object?> items;
    private readonly byte[] sepBytes;
    private readonly string sepStr;

    public Utf8ObjectJoinFormatter(IEnumerable<object?> items, string separator = ", ")
    {
        this.items = items ?? Array.Empty<object?>();
        sepStr = separator ?? string.Empty;
        sepBytes = Encoding.UTF8.GetBytes(sepStr);
    }

    public bool TryFormat(
        Span<byte> utf8Destination,
        out int bytesWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
        => Utf8JoinFormatHelper.TryWriteEnumerable(
            items,
            sepBytes,
            utf8Destination,
            out bytesWritten,
            new Utf8JoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => Utf8JoinFormatHelper.TryWriteObjectElement(item, dest, ctx, ref total, out written));

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        var state = (Formatter: this, Format: format, Provider: formatProvider);
        return Utf8JoinPoolHelper.DecodeFromPool(
            64,
            state,
            static (s, buf, size) =>
            {
                bool ok = s.Formatter.TryFormat(buf.AsSpan(0, size), out int written, s.Format.AsSpan(), s.Provider);
                return (ok, written);
            });
    }
}

public readonly struct Utf8ListJoinFormatter<T> : IUtf8SpanFormattable
    where T : IUtf8SpanFormattable
{
    private readonly List<T> items;
    private readonly byte[] sepBytes;
    private readonly string sepStr;

    public Utf8ListJoinFormatter(List<T> items, string separator = ", ")
    {
        this.items = items;
        sepStr = separator ?? string.Empty;
        sepBytes = Encoding.UTF8.GetBytes(sepStr);
    }

    public bool TryFormat(
        Span<byte> utf8Destination,
        out int bytesWritten,
        ReadOnlySpan<char> format,
        IFormatProvider? provider)
    {
        ReadOnlySpan<T> span = items is null ? default : CollectionsMarshal.AsSpan(items);
        return Utf8JoinFormatHelper.TryWriteSpan(
            span,
            sepBytes,
            utf8Destination,
            out bytesWritten,
            new Utf8JoinFormatHelper.FormatContext(format, provider),
            static (item, dest, ref total, ctx, out written)
                => Utf8JoinFormatHelper.TryWriteFormattableElement(item, dest, ctx, ref total, out written));
    }

    public override string ToString() => ToString(null, null);

    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        var state = (Formatter: this, Format: format, Provider: formatProvider);
        return Utf8JoinPoolHelper.DecodeFromPool(
            items is null ? 64 : items.Count * 8,
            state,
            static (s, buf, size) =>
            {
                bool ok = s.Formatter.TryFormat(buf.AsSpan(0, size), out int written, s.Format.AsSpan(), s.Provider);
                return (ok, written);
            });
    }
}