using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NSubstitute;
using NUnit.Framework;

namespace Mis.Text.Tests;

[TestFixture]
public class CharJoinTests
{
    private static string FormatToString<T>(T formatter, string? format = null, IFormatProvider? provider = null)
        where T : ISpanFormattable
    {
        Span<char> buffer = stackalloc char[256];
        if (!formatter.TryFormat(buffer, out int written, format.AsSpan(), provider))
            Assert.Fail("TryFormat a échoué avec un buffer de 256 caractères.");

        return buffer[..written].ToString();
    }

    [Test]
    public void Join_IntArray_FormatsWithDefaultAndCustomSeparator()
    {
        int[] numbers = [1, 2, 3, 4];

        Assert.Multiple(() =>
        {
            Assert.That(FormatToString(CharJoin.Join(numbers)), Is.EqualTo("1, 2, 3, 4"));
            Assert.That(FormatToString(CharJoin.Join(numbers, " | ")), Is.EqualTo("1 | 2 | 3 | 4"));
            Assert.That(FormatToString(CharJoin.Join(numbers, "")), Is.EqualTo("1234"));
        });
    }

    [Test]
    public void Join_FormattableArray_AppliesFormatAndCultureProvider()
    {
        double[] values = [12.5, 100.25];
        var frCulture = CultureInfo.GetCultureInfo("fr-FR");
        var enCulture = CultureInfo.InvariantCulture;

        Assert.Multiple(() =>
        {
            Assert.That(FormatToString(CharJoin.Join(values, " ; "), "F2", frCulture), Is.EqualTo("12,50 ; 100,25"));
            Assert.That(FormatToString(CharJoin.Join(values, " ; "), "F2", enCulture), Is.EqualTo("12.50 ; 100.25"));
        });
    }

    [Test]
    public void Join_FormattableArray_PassesProviderAndFormatToSpanFormattable()
    {
        var provider = Substitute.For<IFormatProvider>();
        var item = new RecordingSpanFormattable("XYZ", shouldSucceed: true);

        ISpanFormattable[] items = [item];
        var formatter = CharJoin.Join(items, ",");

        string result = FormatToString(formatter, "G", provider);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("XYZ"));
            Assert.That(item.CallCount, Is.EqualTo(1));
            Assert.That(item.LastFormat, Is.EqualTo("G"));
            Assert.That(item.LastProvider, Is.SameAs(provider));
        });
    }

    [Test]
    public void Join_StringArray_FormatsStringsAndHandlesEmptyOrNullArray()
    {
        string?[] words = ["alpha", "beta", "gamma"];
        string formatted = FormatToString(CharJoin.Join(words));

        Span<char> buffer = stackalloc char[64];
        bool emptyOk = CharJoin.Join(Array.Empty<string?>()).TryFormat(buffer, out int emptyWritten, default, null);
        bool nullOk = CharJoin.Join((string?[]?)null).TryFormat(buffer, out int nullWritten, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(formatted, Is.EqualTo("alpha, beta, gamma"));
            Assert.That(emptyOk, Is.True);
            Assert.That(emptyWritten, Is.EqualTo(0));
            Assert.That(nullOk, Is.True);
            Assert.That(nullWritten, Is.EqualTo(0));
        });
    }

    [Test]
    public void Join_StringArray_WithNullElement_TreatsNullAsEmptySpan()
    {
        string?[] wordsWithNull = ["un", null, "trois"];
        var formatter = CharJoin.Join(wordsWithNull, ", ");

        Assert.That(FormatToString(formatter), Is.EqualTo("un, , trois"));
    }

    [Test]
    public void Join_ListOfInt_UsesListFormatterAndFormatsValues()
    {
        var list = new List<int> { 10, 20, 30 };

        var formatter = CharJoin.Join(list, "-");
        string formatted = FormatToString(formatter);
        string toStringResult = formatter.ToString();
        string toStringWithFormat = formatter.ToString("D2", CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(formatter, Is.TypeOf<CharListJoinFormatter<int>>());
            Assert.That(formatted, Is.EqualTo("10-20-30"));
            Assert.That(toStringResult, Is.EqualTo("10-20-30"));
            Assert.That(toStringWithFormat, Is.EqualTo("10-20-30"));
        });
    }

    [Test]
    public void Join_Enumerable_UsesEnumerableFormattableFormatterAndSkipsNullElements()
    {
        IEnumerable<RecordingSpanFormattable?> items =
        [
            new("A", shouldSucceed: true),
            null,
            new("B", shouldSucceed: true)
        ];

        var formatter = CharJoin.Join(items, "-");
        string formatted = FormatToString(formatter);
        string toStringResult = formatter.ToString();
        string toStringWithFormat = formatter.ToString(null, CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(formatter, Is.InstanceOf<CharJoinFormatter<RecordingSpanFormattable?>>());
            Assert.That(formatted, Is.EqualTo("A--B"));
            Assert.That(toStringResult, Is.EqualTo("A--B"));
            Assert.That(toStringWithFormat, Is.EqualTo("A--B"));
        });
    }

    [Test]
    public void JoinObjects_HandlesSpanFormattableToStringAndNulls()
    {
        var nonSpanObj = new CustomNonSpanObject("custom-obj");
        object?[] mixed = [10, "texte", null, nonSpanObj, new NullToStringObject(), new EmptyToStringObject()];

        var formatter = CharJoin.JoinObjects(mixed, " / ");
        string formatted = FormatToString(formatter);
        string toStringResult = formatter.ToString();

        Assert.Multiple(() =>
        {
            Assert.That(formatter, Is.TypeOf<ObjectJoinFormatter>());
            Assert.That(formatted, Is.EqualTo("10 / texte /  / custom-obj /  / "));
            Assert.That(toStringResult, Is.EqualTo("10 / texte /  / custom-obj /  / "));
        });
    }

    [Test]
    public void Join_EmptyOrNullCollections_ReturnsTrueWithZeroCharsWritten()
    {
        Span<char> buffer = stackalloc char[32];

        bool ok1 = CharJoin.Join(Array.Empty<int>()).TryFormat(buffer, out int w1, default, null);
        bool ok2 = CharJoin.Join((IEnumerable<int>?)null).TryFormat(buffer, out int w2, default, null);
        bool ok3 = CharJoin.Join(new List<int>()).TryFormat(buffer, out int w3, default, null);
        bool ok4 = CharJoin.Join((List<int>?)null).TryFormat(buffer, out int w4, default, null);
        bool ok5 = CharJoin.JoinObjects(Array.Empty<object?>()).TryFormat(buffer, out int w5, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(ok1, Is.True);
            Assert.That(w1, Is.EqualTo(0));

            Assert.That(ok2, Is.True);
            Assert.That(w2, Is.EqualTo(0));

            Assert.That(ok3, Is.True);
            Assert.That(w3, Is.EqualTo(0));

            Assert.That(ok4, Is.True);
            Assert.That(w4, Is.EqualTo(0));

            Assert.That(ok5, Is.True);
            Assert.That(w5, Is.EqualTo(0));
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(6)]
    public void TryFormat_IntArray_DestinationTooSmall_ReturnsFalseAndResetsCharsWritten(int bufferSize)
    {
        int[] numbers = [10, 20, 30];
        var formatter = CharJoin.Join(numbers, ", ");

        Span<char> smallBuffer = new char[bufferSize];
        bool result = formatter.TryFormat(smallBuffer, out int charsWritten, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.False);
            Assert.That(charsWritten, Is.EqualTo(0));
        });
    }

    [TestCase("array")]
    [TestCase("string-array")]
    [TestCase("list")]
    [TestCase("enumerable")]
    [TestCase("object")]
    public void TryFormat_AllCharFormatters_WhenBufferTooSmall_ReturnsFalseAndZeroChars(string kind)
    {
        Span<char> tiny = stackalloc char[2];
        int written = 0;

        bool result = kind switch
        {
            "array" => CharJoin.Join(new[] { 100, 200 }, ", ").TryFormat(tiny, out written, default, null),
            "string-array" => CharJoin.Join(new string?[] { "bonjour", "monde" }, ", ").TryFormat(tiny, out written, default, null),
            "list" => CharJoin.Join(new List<int> { 100, 200 }, ", ").TryFormat(tiny, out written, default, null),
            "enumerable" => CharJoin.Join((IEnumerable<int>)new[] { 100, 200 }, ", ").TryFormat(tiny, out written, default, null),
            "object" => CharJoin.JoinObjects(new object?[] { "bonjour", 200 }, ", ").TryFormat(tiny, out written, default, null),
            _ => false
        };

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.False);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryFormat_WhenSpanFormattableFails_ReturnsFalseAndZeroChars()
    {
        var failingItem = new RecordingSpanFormattable("ERR", shouldSucceed: false);
        Span<char> buffer = stackalloc char[64];

        bool okArray = CharJoin.Join(new ISpanFormattable[] { failingItem }, ", ").TryFormat(buffer, out int w1, default, null);
        bool okObjects = CharJoin.JoinObjects([failingItem], ", ").TryFormat(buffer, out int w2, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(okArray, Is.False);
            Assert.That(w1, Is.EqualTo(0));
            Assert.That(okObjects, Is.False);
            Assert.That(w2, Is.EqualTo(0));
        });
    }

    [Test]
    public void CharFormatters_ToStringVariants_ReturnExpectedStrings()
    {
        int[] arr = [1, 2];
        string?[] strArr = ["a", "b"];

        Assert.Multiple(() =>
        {
            Assert.That(CharJoin.Join(arr, "-").ToString(), Is.EqualTo("1-2"));
            Assert.That(CharJoin.Join(arr, "-").ToString(null, null), Is.EqualTo("1-2"));
            Assert.That(CharJoin.Join(strArr, "-").ToString(), Is.EqualTo("a-b"));
            Assert.That(CharJoin.Join(strArr, "-").ToString(null, null), Is.EqualTo("a-b"));
        });
    }

    [Test]
    public void StringInterpolation_UsesISpanFormattable()
    {
        int[] items = [7, 8, 9];
        string formatted = $"{CharJoin.Join(items, ";")}";

        Assert.That(formatted, Is.EqualTo("7;8;9"));
    }

    [Test]
    public void TryFormat_IntArray_DoesNotAllocate()
    {
        int[] items = [7, 8, 9];
        Span<char> buffer = stackalloc char[32];

        var formatter = CharJoin.Join(items, ";");
        // Warmup JIT
        Assert.That(formatter.TryFormat(buffer, out _, default, null), Is.True);

        long before = GC.GetAllocatedBytesForCurrentThread();
        bool ok = formatter.TryFormat(buffer, out int written, default, null);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(written, Is.EqualTo(5));
            Assert.That(allocated, Is.Zero);
        });
    }

    [Test]
    public void ToString_WithFormatAndProvider_ForwardsToArrayItems()
    {
        var provider = Substitute.For<IFormatProvider>();
        var item = new RecordingSpanFormattable("A", shouldSucceed: true);
        var formatter = CharJoin.Join(new ISpanFormattable[] { item }, ",");

        string result = formatter.ToString("N2", provider);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("A"));
            Assert.That(item.CallCount, Is.EqualTo(1));
            Assert.That(item.LastFormat, Is.EqualTo("N2"));
            Assert.That(item.LastProvider, Is.SameAs(provider));
        });
    }

    [Test]
    public void TryFormat_CharJoinFormatter_WhenBufferFitsFirstItemButNotSeparator_ReturnsFalseAndZeroChars()
    {
        // "abc" (3) + 1 char restant < ", " (2 chars) => échec sur le séparateur
        Span<char> buffer = stackalloc char[4];
        RecordingSpanFormattable[] formattables =
        {
            new("abc", shouldSucceed: true),
            new("def", shouldSucceed: true)
        };

        bool ok = CharJoin.Join(formattables, ", ").TryFormat(buffer, out int written, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryFormat_WhenBufferFitsFirstItemAndSeparatorButFailsOnSecondItem_ReturnsFalseAndZeroChars()
    {
        // "ab" (2) + "," (1) + 1 char partiel sur "cde" (3) => buffer de 4
        Span<char> buffer = stackalloc char[4];

        bool okStringArray = CharJoin.Join(new string?[] { "ab", "cde" }, ",").TryFormat(buffer, out int w1, default, null);
        bool okList = CharJoin.Join(new List<int> { 12, 345 }, ",").TryFormat(buffer, out int w2, default, null);
        bool okEnumerable = CharJoin.Join((IEnumerable<int>)new[] { 12, 345 }, ",").TryFormat(buffer, out int w3, default, null);
        bool okObjects = CharJoin.JoinObjects(new object?[] { "ab", "cde" }, ",").TryFormat(buffer, out int w4, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(okStringArray, Is.False);
            Assert.That(w1, Is.EqualTo(0));

            Assert.That(okList, Is.False);
            Assert.That(w2, Is.EqualTo(0));

            Assert.That(okEnumerable, Is.False);
            Assert.That(w3, Is.EqualTo(0));

            Assert.That(okObjects, Is.False);
            Assert.That(w4, Is.EqualTo(0));
        });
    }

    [Test]
    public void ToString_Enumerable_SinglePassSequenceExceedingInitialPool_MaterializesOnceAndResizes()
    {
        var items = SinglePassFormattableSequence(count: 20, prefix: "item-longue-");
        var formatter = CharJoin.Join(items, " | ");

        string result = formatter.ToString();

        Assert.That(result, Does.StartWith("item-longue-0 | item-longue-1"));
        Assert.That(result.Length, Is.GreaterThan(128));
    }

    [Test]
    public void ToString_ObjectJoinFormatter_ExceedingPoolSize_FormatsCompleteOutput()
    {
        object?[] items = Enumerable.Range(0, 30)
            .Select(i => (object?)$"valeur-{i:D2}-padding")
            .ToArray();

        string result = CharJoin.JoinObjects(items, ";").ToString();

        Assert.That(result, Does.Contain("valeur-00-padding;valeur-01-padding"));
        Assert.That(result, Does.EndWith("valeur-29-padding"));
    }

    [Test]
    public void Join_NullSeparator_TreatsAsEmptyString()
    {
        int[] numbers = [1, 2, 3];
        var formatter = CharJoin.Join(numbers, separator: null!);

        Assert.Multiple(() =>
        {
            Assert.That(FormatToString(formatter), Is.EqualTo("123"));
            Assert.That(formatter.ToString(), Is.EqualTo("123"));
        });
    }

    [Test]
    public void Join_Enumerable_WithLeadingMiddleAndTrailingNulls_FormatsExpectedSeparators()
    {
        IEnumerable<RecordingSpanFormattable?> items =
        [
            null,
            new("A", shouldSucceed: true),
            null,
            new("B", shouldSucceed: true),
            null
        ];

        var formatter = CharJoin.Join(items, "-");

        Assert.Multiple(() =>
        {
            Assert.That(FormatToString(formatter), Is.EqualTo("-A--B-"));
            Assert.That(formatter.ToString(), Is.EqualTo("-A--B-"));
        });
    }

    [Test]
    public void TryFormat_ObjectJoinFormatter_WhenSpanFormattableFails_DoesNotFallbackToToString()
    {
        var failing = new RecordingSpanFormattable("FALLBACK", shouldSucceed: false);
        Span<char> buffer = stackalloc char[64];

        bool ok = CharJoin.JoinObjects([failing], ", ").TryFormat(buffer, out int written, default, null);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(written, Is.EqualTo(0));
        });
    }

    private static IEnumerable<RecordingSpanFormattable?> SinglePassFormattableSequence(int count, string prefix)
    {
        bool consumed = false;
        if (consumed)
            throw new InvalidOperationException("La séquence ne doit être énumérée qu'une seule fois.");

        consumed = true;
        for (int i = 0; i < count; i++)
            yield return new RecordingSpanFormattable($"{prefix}{i}", shouldSucceed: true);
    }

    private sealed class RecordingSpanFormattable(string output, bool shouldSucceed) : ISpanFormattable
    {
        public int CallCount { get; private set; }
        public string? LastFormat { get; private set; }
        public IFormatProvider? LastProvider { get; private set; }

        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            CallCount++;
            LastFormat = format.IsEmpty ? null : format.ToString();
            LastProvider = provider;

            if (!shouldSucceed || output.Length > destination.Length)
            {
                charsWritten = 0;
                return false;
            }

            output.AsSpan().CopyTo(destination);
            charsWritten = output.Length;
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
