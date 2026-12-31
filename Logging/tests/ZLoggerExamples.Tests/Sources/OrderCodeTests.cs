using System;
using System.Globalization;
using System.Text;
using Mis.ZLoggerExamples;
using NUnit.Framework;

namespace Mis.ZLoggerExamples.Tests;

[TestFixture]
public sealed class OrderCodeTests
{
    [Test]
    public void ToString_UsesOrderPrefix()
    {
        Assert.That(new OrderCode(42).ToString(), Is.EqualTo("ORD-42"));
    }

    [Test]
    public void ToString_AppliesNumericFormat()
    {
        Assert.That(
            new OrderCode(42).ToString("D4", CultureInfo.InvariantCulture),
            Is.EqualTo("ORD-0042"));
    }

    [Test]
    public void TryFormat_CharDestinationFormatsCode()
    {
        Span<char> destination = stackalloc char[16];

        bool success = new OrderCode(42).TryFormat(
            destination,
            out int charsWritten,
            "D4".AsSpan(),
            CultureInfo.InvariantCulture);

        Assert.That(success, Is.True);
        Assert.That(destination[..charsWritten].ToString(), Is.EqualTo("ORD-0042"));
    }

    [Test]
    public void TryFormat_Utf8DestinationFormatsCode()
    {
        Span<byte> destination = stackalloc byte[16];

        bool success = new OrderCode(42).TryFormat(
            destination,
            out int bytesWritten,
            "D4".AsSpan(),
            CultureInfo.InvariantCulture);

        Assert.That(success, Is.True);
        Assert.That(Encoding.UTF8.GetString(destination[..bytesWritten]), Is.EqualTo("ORD-0042"));
    }

    [Test]
    public void TryFormat_ReturnsFalseWhenDestinationIsTooSmall()
    {
        Span<char> charDestination = stackalloc char[5];
        Span<byte> utf8Destination = stackalloc byte[5];

        bool charSuccess = new OrderCode(42).TryFormat(
            charDestination,
            out int charsWritten,
            default,
            CultureInfo.InvariantCulture);
        bool utf8Success = new OrderCode(42).TryFormat(
            utf8Destination,
            out int bytesWritten,
            default,
            CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(charSuccess, Is.False);
            Assert.That(charsWritten, Is.Zero);
            Assert.That(utf8Success, Is.False);
            Assert.That(bytesWritten, Is.Zero);
        });
    }
}
