using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NSubstitute;
using NUnit.Framework;

namespace Mis.Text.Tests;

[TestFixture]
public class Utf8JoinTests
{
    private static string FormatToUtf8String(
        IUtf8SpanFormattable formatter,
        string? format = null,
        IFormatProvider? provider = null)
    {
        Span<byte> buffer = stackalloc byte[256];
        if (!formatter.TryFormat(buffer, out int written, format.AsSpan(), provider))
            Assert.Fail("TryFormat a échoué avec un buffer UTF-8 de 256 octets.");

        return Encoding.UTF8.GetString(buffer[..written]);
    }

    private static string FormatToUtf8String(
        Utf8SpanJoinFormatter<int> formatter,
        string? format = null,
        IFormatProvider? provider = null)
    {
        Span<byte> buffer = stackalloc byte[256];
        if (!formatter.TryFormat(buffer, out int written, format.AsSpan(), provider))
            Assert.Fail("TryFormat a échoué avec un buffer UTF-8 de 256 octets.");

        return Encoding.UTF8.GetString(buffer[..written]);
    }

    [Test]
    public void Join_IntArray_FormatsWithDefaultAndCustomSeparator()
    {
        int[] numbers = [1, 2, 3, 4];

        string sDefault = FormatToUtf8String(Utf8Join.Join(numbers));
        string sPipe = FormatToUtf8String(Utf8Join.Join(numbers, " | "));
        string sEmpty = FormatToUtf8String(Utf8Join.Join(numbers, ""));

        Assert.Multiple(() =>
        {
            Assert.That(sDefault, Is.EqualTo("1, 2, 3, 4"));
            Assert.That(sPipe, Is.EqualTo("1 | 2 | 3 | 4"));
            Assert.That(sEmpty, Is.EqualTo("1234"));
        });
    }

    [Test]
    public void Join_FormattableArray_AppliesFormatAndCultureProvider()
    {
        double[] values = [12.5, 100.25];
        var frCulture = CultureInfo.GetCultureInfo("fr-FR");
        var enCulture = CultureInfo.InvariantCulture;

        string frFormatted = FormatToUtf8String(Utf8Join.Join(values, " ; "), "F2", frCulture);
        string enFormatted = FormatToUtf8String(Utf8Join.Join(values, " ; "), "F2", enCulture);

        Assert.Multiple(() =>
        {
            Assert.That(frFormatted, Is.EqualTo("12,50 ; 100,25"));
            Assert.That(enFormatted, Is.EqualTo("12.50 ; 100.25"));
        });
    }

    [Test]
    public void Join_FormattableArray_PassesFormatAndProviderToUtf8Formattable()
    {
        var provider = Substitute.For<IFormatProvider>();
        var item = new RecordingUtf8Formattable("OK-42", shouldSucceed: true);

        IUtf8SpanFormattable[] items = [item];
        var formatter = Utf8Join.Join(items, ",");

        string result = FormatToUtf8String(formatter, "X4", provider);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("OK-42"));
            Assert.That(item.CallCount, Is.EqualTo(1));
            Assert.That(item.LastFormat, Is.EqualTo("X4"));
            Assert.That(item.LastProvider, Is.SameAs(provider));
        });
    }

    [Test]
    public void Join_ReadOnlySpan_FormatsWithoutHeapAllocationAndHandlesEmptySpan()
    {
        int[] source = [5, 10, 15];
        ReadOnlySpan<int> span = source;
        ReadOnlySpan<byte> sep = " -> "u8;

        string formatted = FormatToUtf8String(Utf8Join.Join(span, sep));

        Span<byte> buffer = stackalloc byte[32];
        var emptyFormatter = Utf8Join.Join(ReadOnlySpan<int>.Empty, ","u8);
        bool ok = emptyFormatter.TryFormat(buffer, out int written, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(formatted, Is.EqualTo("5 -> 10 -> 15"));
            Assert.That(ok, Is.True);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryFormat_IntReadOnlySpan_DoesNotAllocate()
    {
        int[] source = [5, 10, 15];
        ReadOnlySpan<int> span = source;
        ReadOnlySpan<byte> separator = " -> "u8;
        Span<byte> buffer = stackalloc byte[32];

        var warmup = Utf8Join.Join(span, separator);
        Assert.That(warmup.TryFormat(buffer, out _, default, null), Is.True);

        int directValue = 7;
        long directBefore = GC.GetAllocatedBytesForCurrentThread();
        directValue.TryFormat(buffer, out _, default, null);
        long directAllocated = GC.GetAllocatedBytesForCurrentThread() - directBefore;

        long before = GC.GetAllocatedBytesForCurrentThread();
        var formatter = Utf8Join.Join(span, separator);
        bool ok = formatter.TryFormat(buffer, out int written, default, null);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(written, Is.EqualTo(13));
            Assert.That(directAllocated, Is.Zero);
            Assert.That(allocated, Is.Zero);
        });
    }

    [Test]
    public void Join_ListOfInt_UsesListFormatterAndFormatsValues()
    {
        var list = new List<int> { 10, 20, 30 };

        var formatter = Utf8Join.Join(list, "-");
        string formatted = FormatToUtf8String(formatter);
        string toStringResult = formatter.ToString();
        string toStringWithFormat = formatter.ToString("D2", CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Multiple(() =>
        {
            Assert.That(formatter, Is.TypeOf<Utf8ListJoinFormatter<int>>());
            Assert.That(formatted, Is.EqualTo("10-20-30"));
            Assert.That(toStringResult, Is.EqualTo("10-20-30"));
            Assert.That(toStringWithFormat, Is.EqualTo("10-20-30"));
        });
    }

    [Test]
    public void Join_Enumerable_UsesEnumerableFormattableFormatterAndSkipsNullElements()
    {
        IEnumerable<RecordingUtf8Formattable?> items =
        [
            new("77", shouldSucceed: true),
            null,
            new("88", shouldSucceed: true)
        ];

        var formatter = Utf8Join.Join(items, ", ");
        string formatted = FormatToUtf8String(formatter);
        string toStringResult = formatter.ToString();
        string toStringWithFormat = formatter.ToString(null, null);

        Assert.Multiple(() =>
        {
            Assert.That(formatter, Is.InstanceOf<Utf8JoinFormatter<RecordingUtf8Formattable?>>());
            Assert.That(formatted, Is.EqualTo("77, , 88"));
            Assert.That(toStringResult, Is.EqualTo("77, , 88"));
            Assert.That(toStringWithFormat, Is.EqualTo("77, , 88"));
        });
    }

    [Test]
    public void Join_EnumerableOfObjects_HandlesUtf8FormattableFallbackTypesToStringAndNulls()
    {
        var utf8Item = new RecordingUtf8Formattable("custom", shouldSucceed: true);
        var customObj = new CustomNonSpanObject("café");
        var guid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var date = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
        var frenchCulture = CultureInfo.GetCultureInfo("fr-FR");
        string expectedDecimal = 12.5d.ToString(CultureInfo.CurrentCulture);
        string expectedDate = date.ToString(CultureInfo.CurrentCulture);
        string expectedFrenchDecimal = 12.5d.ToString(frenchCulture);
        string expectedFrenchDate = date.ToString(frenchCulture);

        string Expected(string decimalValue, string dateValue)
            => $"custom | 42 | 1234567890123 | {decimalValue} | True | {guid} | {dateValue} |  | café |  | ";

        object?[] mixed =
        [
            utf8Item,
            42,
            1234567890123L,
            12.5d,
            true,
            guid,
            date,
            null,
            customObj,
            new NullToStringObject(),
            new EmptyToStringObject()
        ];

        var formatter = Utf8Join.Join(mixed, " | ");
        string formatted = FormatToUtf8String(formatter);
        string expected = Expected(expectedDecimal, expectedDate);
        string expectedFrench = Expected(expectedFrenchDecimal, expectedFrenchDate);

        Assert.Multiple(() =>
        {
            Assert.That(formatter, Is.TypeOf<Utf8ObjectJoinFormatter>());
            Assert.That(formatted, Is.EqualTo(expected));
            Assert.That(formatter.ToString(), Is.EqualTo(expected));
            Assert.That(formatter.ToString(null, frenchCulture), Is.EqualTo(expectedFrench));
        });
    }

    [Test]
    public void TryFormat_ObjectWithUtf16String_WhenBufferTooSmallForUtf8Conversion_ReturnsFalseAndZeroBytes()
    {
        // "café" occupe 5 octets en UTF-8 ('c','a','f',0xC3,0xA9) ; un buffer de 3 octets échoue sur Utf8.FromUtf16
        Span<byte> tooSmallForUtf8 = stackalloc byte[3];
        var formatter = Utf8Join.Join(new object?[] { new CustomNonSpanObject("café") }, ", ");

        bool ok = formatter.TryFormat(tooSmallForUtf8, out int written, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(5)]
    public void TryFormat_DestinationTooSmall_ReturnsFalseAndResetsBytesWritten(int bufferSize)
    {
        int[] numbers = [10, 20, 30];
        var formatter = Utf8Join.Join(numbers, ", ");

        byte[] heapBuffer = new byte[bufferSize];
        Span<byte> smallBuffer = heapBuffer;
        bool result = formatter.TryFormat(smallBuffer, out int bytesWritten, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.False);
            Assert.That(bytesWritten, Is.EqualTo(0));
        });
    }

    [TestCase("array")]
    [TestCase("span")]
    [TestCase("list")]
    [TestCase("enumerable")]
    [TestCase("object")]
    public void TryFormat_AllUtf8Formatters_WhenBufferTooSmall_ReturnsFalseAndZeroBytes(string kind)
    {
        Span<byte> tiny = stackalloc byte[2];
        int written = 0;

        bool result = kind switch
        {
            "array" => Utf8Join.Join(new[] { 100, 200 }, ", ").TryFormat(tiny, out written, default, null),
            "span" => Utf8Join.Join((ReadOnlySpan<int>)new[] { 100, 200 }, ", "u8).TryFormat(tiny, out written, default, null),
            "list" => Utf8Join.Join(new List<int> { 100, 200 }, ", ").TryFormat(tiny, out written, default, null),
            "enumerable" => Utf8Join.Join((IEnumerable<int>)new[] { 100, 200 }, ", ").TryFormat(tiny, out written, default, null),
            "object" => Utf8Join.Join(new object?[] { "bonjour", 200 }, ", ").TryFormat(tiny, out written, default, null),
            _ => false
        };

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.False);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryFormat_WhenUtf8FormattableFails_ReturnsFalseAndZeroBytes()
    {
        var failingItem = new RecordingUtf8Formattable("ERR", shouldSucceed: false);
        IUtf8SpanFormattable[] items = [failingItem];
        Span<byte> buffer = stackalloc byte[64];

        bool ok = Utf8Join.Join(items, ", ").TryFormat(buffer, out int written, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    [Test]
    public void Utf8TryFormat_UsesIUtf8SpanFormattable()
    {
        int[] items = [7, 8, 9];
        Span<byte> buffer = stackalloc byte[64];

        IUtf8SpanFormattable formatter = Utf8Join.Join(items, ";");
        bool ok = formatter.TryFormat(buffer, out int bytesWritten, default, null);
        string decoded = Encoding.UTF8.GetString(buffer[..bytesWritten]);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(decoded, Is.EqualTo("7;8;9"));
        });
    }

    [Test]
    public void Utf8SpanJoinFormatter_ToString_FormatsSpanAndHandlesEmpty()
    {
        int[] source = [10, 20, 30];
        var formatter = Utf8Join.Join((ReadOnlySpan<int>)source, " | "u8);
        string formatted = formatter.ToString();

        var emptyFormatter = Utf8Join.Join(ReadOnlySpan<int>.Empty, ","u8);
        string emptyFormatted = emptyFormatter.ToString();

        Assert.Multiple(() =>
        {
            Assert.That(formatted, Is.EqualTo("10 | 20 | 30"));
            Assert.That(emptyFormatted, Is.EqualTo(string.Empty));
        });
    }

    [Test]
    public void Utf8ArrayAndSpan_ToString_WhenOutputExceedsEstimatedLength_DoublesBufferAndSucceeds()
    {
        // Chaque élément fait 64 octets UTF-8 alors que l'estimation initiale réserve 8 octets par élément
        string longChunk = new('é', 32);
        var items = new[]
        {
            new RecordingUtf8Formattable(longChunk, shouldSucceed: true),
            new RecordingUtf8Formattable(longChunk, shouldSucceed: true),
            new RecordingUtf8Formattable(longChunk, shouldSucceed: true),
            new RecordingUtf8Formattable(longChunk, shouldSucceed: true)
        };

        var arrayFormatter = new Utf8ArrayJoinFormatter<RecordingUtf8Formattable>(items, " — "u8.ToArray());
        var spanFormatter = Utf8Join.Join((ReadOnlySpan<RecordingUtf8Formattable>)items, " — "u8);

        string arrayText = arrayFormatter.ToString();
        string spanText = spanFormatter.ToString();
        string expected = string.Join(" — ", items);

        Assert.Multiple(() =>
        {
            Assert.That(arrayText, Is.EqualTo(expected));
            Assert.That(spanText, Is.EqualTo(expected));
        });
    }

    [Test]
    public void Utf8ArrayJoinFormatter_ToString_WithoutAndWithFormatAndProvider()
    {
        double[] values = [12.5, 100.25];
        var frCulture = CultureInfo.GetCultureInfo("fr-FR");
        var enCulture = CultureInfo.InvariantCulture;

        var defaultFormatter = Utf8Join.Join(values, " ; ");

        string currentFormatted;
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            currentFormatted = defaultFormatter.ToString();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        string frFormatted = defaultFormatter.ToString("F2", frCulture);
        string enFormatted = defaultFormatter.ToString("F2", enCulture);

        var emptyFormatter = Utf8Join.Join(Array.Empty<double>(), ", ");
        string emptyDefault = emptyFormatter.ToString();
        string emptyFr = emptyFormatter.ToString("F2", frCulture);

        Assert.Multiple(() =>
        {
            Assert.That(currentFormatted, Is.EqualTo("12.5 ; 100.25"));
            Assert.That(frFormatted, Is.EqualTo("12,50 ; 100,25"));
            Assert.That(enFormatted, Is.EqualTo("12.50 ; 100.25"));
            Assert.That(emptyDefault, Is.EqualTo(string.Empty));
            Assert.That(emptyFr, Is.EqualTo(string.Empty));
        });
    }

    [Test]
    public void Utf8ArrayJoinFormatter_ToStringWithFormat_ForwardsFormatAndProvider()
    {
        var provider = Substitute.For<IFormatProvider>();
        var item = new RecordingUtf8Formattable("VAL", shouldSucceed: true);
        var formatter = Utf8Join.Join(new IUtf8SpanFormattable[] { item }, ",");

        string result = formatter.ToString("N1", provider);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("VAL"));
            Assert.That(item.CallCount, Is.EqualTo(1));
            Assert.That(item.LastFormat, Is.EqualTo("N1"));
            Assert.That(item.LastProvider, Is.SameAs(provider));
        });
    }

    [Test]
    public void Utf8EnumerableListAndObjectToString_ForwardsFormatAndProvider()
    {
        var provider = Substitute.For<IFormatProvider>();
        var enumerableItem = new RecordingUtf8Formattable("ENUM", shouldSucceed: true);
        var listItem = new RecordingUtf8Formattable("LIST", shouldSucceed: true);
        var objectItem = new RecordingUtf8Formattable("OBJECT", shouldSucceed: true);

        string enumerableResult = Utf8Join
            .Join((IEnumerable<IUtf8SpanFormattable?>)new IUtf8SpanFormattable[] { enumerableItem }, ",")
            .ToString("N1", provider);
        string listResult = Utf8Join
            .Join(new List<IUtf8SpanFormattable> { listItem }, ",")
            .ToString("N2", provider);
        string objectResult = Utf8Join
            .Join(new object?[] { objectItem }, ",")
            .ToString("N3", provider);

        Assert.Multiple(() =>
        {
            Assert.That(enumerableResult, Is.EqualTo("ENUM"));
            Assert.That(enumerableItem.LastFormat, Is.EqualTo("N1"));
            Assert.That(enumerableItem.LastProvider, Is.SameAs(provider));

            Assert.That(listResult, Is.EqualTo("LIST"));
            Assert.That(listItem.LastFormat, Is.EqualTo("N2"));
            Assert.That(listItem.LastProvider, Is.SameAs(provider));

            Assert.That(objectResult, Is.EqualTo("OBJECT"));
            Assert.That(objectItem.LastFormat, Is.EqualTo("N3"));
            Assert.That(objectItem.LastProvider, Is.SameAs(provider));
        });
    }

    [Test]
    public void TryFormat_Utf8Array_EmptyArray_ReturnsTrueWithZeroBytes()
    {
        Span<byte> buffer = stackalloc byte[16];
        bool ok = Utf8Join.Join(Array.Empty<int>(), ", ").TryFormat(buffer, out int written, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryFormat_Utf8_WhenBufferFitsFirstItemAndSeparatorButFailsOnSecondItem_ReturnsFalseAndZeroBytes()
    {
        // "12" (2 octets) + "," (1 octet) + 1 octet partiel sur "345" (3 octets) => buffer de 4 octets
        Span<byte> buffer = stackalloc byte[4];

        bool okArray = Utf8Join.Join(new[] { 12, 345 }, ",").TryFormat(buffer, out int w1, default, null);
        bool okSpan = Utf8Join.Join((ReadOnlySpan<int>)new[] { 12, 345 }, ","u8).TryFormat(buffer, out int w2, default, null);
        bool okList = Utf8Join.Join(new List<int> { 12, 345 }, ",").TryFormat(buffer, out int w3, default, null);
        bool okEnumerable = Utf8Join.Join((IEnumerable<int>)new[] { 12, 345 }, ",").TryFormat(buffer, out int w4, default, null);
        bool okObjects = Utf8Join.Join(new object?[] { "ab", "cde" }, ",").TryFormat(buffer, out int w5, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(okArray, Is.False);
            Assert.That(w1, Is.EqualTo(0));

            Assert.That(okSpan, Is.False);
            Assert.That(w2, Is.EqualTo(0));

            Assert.That(okList, Is.False);
            Assert.That(w3, Is.EqualTo(0));

            Assert.That(okEnumerable, Is.False);
            Assert.That(w4, Is.EqualTo(0));

            Assert.That(okObjects, Is.False);
            Assert.That(w5, Is.EqualTo(0));
        });
    }

    [Test]
    public void ToString_Utf8Enumerable_SinglePassExceedingEstimatedLength_MaterializesOnce()
    {
        int enumerations = 0;
        IEnumerable<RecordingUtf8Formattable?> Sequence()
        {
            enumerations++;
            if (enumerations > 1)
                throw new InvalidOperationException("La séquence ne doit pas être ré-énumérée.");

            string chunk = new('é', 32); // 64 octets UTF-8 par élément
            for (int i = 0; i < 4; i++)
                yield return new RecordingUtf8Formattable(chunk, shouldSucceed: true);
        }

        var formatter = Utf8Join.Join(Sequence(), " — ");
        string result = formatter.ToString();

        Assert.Multiple(() =>
        {
            Assert.That(enumerations, Is.EqualTo(1));
            Assert.That(result.Length, Is.EqualTo(32 * 4 + 3 * 3));
        });
    }

    [Test]
    public void ToString_EmptyOrNullEnumerablesAndList_ReturnsEmptyString()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Utf8Join.Join(Array.Empty<int>(), ", ").ToString(), Is.EqualTo(string.Empty));
            Assert.That(Utf8Join.Join((int[]?)null, ", ").ToString(), Is.EqualTo(string.Empty));
            Assert.That(Utf8Join.Join((IEnumerable<int>?)null, ", ").ToString(), Is.EqualTo(string.Empty));
            Assert.That(Utf8Join.Join(new List<int>(), "-").ToString(), Is.EqualTo(string.Empty));
            Assert.That(Utf8Join.Join((List<int>?)null, "-").ToString(), Is.EqualTo(string.Empty));
            IEnumerable<object?>? nullEnumerable = null;
            Assert.That(Utf8Join.Join(nullEnumerable, ", ").ToString(), Is.EqualTo(string.Empty));
        });
    }

    [Test]
    public void Join_NullSeparator_TreatsAsEmptySeparator()
    {
        int[] numbers = [1, 2, 3];
        var formatter = Utf8Join.Join(numbers, separator: null!);

        Assert.Multiple(() =>
        {
            Assert.That(FormatToUtf8String(formatter), Is.EqualTo("123"));
            Assert.That(formatter.ToString(), Is.EqualTo("123"));
        });
    }

    [Test]
    public void ToString_Utf8List_WhenOutputExceedsEstimatedLength_DoublesBufferAndSucceeds()
    {
        string chunk = new('é', 32);
        var list = new List<RecordingUtf8Formattable>
        {
            new(chunk, shouldSucceed: true),
            new(chunk, shouldSucceed: true),
            new(chunk, shouldSucceed: true)
        };

        string result = Utf8Join.Join(list, " — ").ToString();
        string expected = string.Join(" — ", list);

        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void TryFormat_WhenBufferFitsFirstItemButNotMultiByteSeparator_ReturnsFalseAndZeroBytes()
    {
        // "abc" (3 octets) + 1 octet restant < "é" (2 octets UTF-8)
        Span<byte> buffer = stackalloc byte[4];
        var items = new[]
        {
            new RecordingUtf8Formattable("abc", shouldSucceed: true),
            new RecordingUtf8Formattable("def", shouldSucceed: true)
        };

        bool ok = Utf8Join.Join(items, "é").TryFormat(buffer, out int written, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    private sealed class RecordingUtf8Formattable(string output, bool shouldSucceed) : IUtf8SpanFormattable
    {
        public int CallCount { get; private set; }
        public string? LastFormat { get; private set; }
        public IFormatProvider? LastProvider { get; private set; }

        public bool TryFormat(
            Span<byte> utf8Destination,
            out int bytesWritten,
            ReadOnlySpan<char> format,
            IFormatProvider? provider)
        {
            CallCount++;
            LastFormat = format.IsEmpty ? null : format.ToString();
            LastProvider = provider;

            byte[] utf8Bytes = Encoding.UTF8.GetBytes(output);
            if (!shouldSucceed || utf8Bytes.Length > utf8Destination.Length)
            {
                bytesWritten = 0;
                return false;
            }

            utf8Bytes.CopyTo(utf8Destination);
            bytesWritten = utf8Bytes.Length;
            return true;
        }

        public string ToString(string? format, IFormatProvider? formatProvider) => output;
        public override string ToString() => output;
    }

    private sealed class CustomNonSpanObject(string value)
    {
        public override string ToString() => value;
    }

    private sealed class NullToStringObject
    {
        public override string? ToString() => null;
    }

    private sealed class EmptyToStringObject
    {
        public override string ToString() => string.Empty;
    }
}
