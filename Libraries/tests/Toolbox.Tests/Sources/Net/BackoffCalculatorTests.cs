using System;
using NUnit.Framework;
using Mis.Net;

namespace Mis.Net.Tests;

[TestFixture]
public sealed class BackoffCalculatorTests
{
    private sealed class FixedRandom(double value) : Random
    {
        public override double NextDouble() => value;
    }

    [Test]
    public void Constructor_WithInvalidInitialDelay_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BackoffCalculator(initialDelay: TimeSpan.FromMilliseconds(-1)));
    }

    [Test]
    public void Constructor_WithMaxDelayLessThanInitialDelay_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BackoffCalculator(
                initialDelay: TimeSpan.FromSeconds(2),
                maxDelay: TimeSpan.FromSeconds(1)));
    }

    [Test]
    public void Constructor_WithMultiplierLessThanOne_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BackoffCalculator(multiplier: 0.9));
    }

    [TestCase(-0.1)]
    [TestCase(1.1)]
    [TestCase(double.NaN)]
    public void Constructor_WithInvalidJitterFactor_ThrowsArgumentOutOfRangeException(double jitterFactor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BackoffCalculator(jitterFactor: jitterFactor));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void Constructor_WithNonFiniteMultiplier_ThrowsArgumentOutOfRangeException(double multiplier)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BackoffCalculator(multiplier: multiplier));
    }

    [TestCase(0)]
    [TestCase(-5)]
    public void GetDelay_WithAttemptLessThanOne_ThrowsArgumentOutOfRangeException(int attempt)
    {
        var calculator = new BackoffCalculator();

        Assert.Throws<ArgumentOutOfRangeException>(() => calculator.GetDelay(attempt));
    }

    [TestCase(1, 250.0)]
    [TestCase(2, 375.0)]
    [TestCase(3, 562.5)]
    [TestCase(4, 843.75)]
    [TestCase(10, 9610.83984375)]
    [TestCase(11, 10_000.0)]
    [TestCase(100, 10_000.0)]
    public void GetDelay_WithoutJitter_ReturnsExpectedExponentialAndCappedDelay(int attempt, double expectedMs)
    {
        var calculator = new BackoffCalculator(jitterFactor: 0.0);

        var delay = calculator.GetDelay(attempt);

        Assert.That(delay.TotalMilliseconds, Is.EqualTo(expectedMs).Within(1e-3));
    }

    [Test]
    public void GetDelay_WithVeryLargeAttempt_DoesNotOverflowAndReturnsMaxDelay()
    {
        var maxDelay = TimeSpan.FromSeconds(10);
        var calculator = new BackoffCalculator(maxDelay: maxDelay, jitterFactor: 0.0);

        var delay = calculator.GetDelay(int.MaxValue);

        Assert.That(delay, Is.EqualTo(maxDelay));
    }

    [Test]
    public void GetDelay_WithZeroInitialDelay_ReturnsZero()
    {
        var calculator = new BackoffCalculator(
            initialDelay: TimeSpan.Zero,
            maxDelay: TimeSpan.FromSeconds(5),
            jitterFactor: 0.5);

        var delay = calculator.GetDelay(3);

        Assert.That(delay, Is.EqualTo(TimeSpan.Zero));
    }

    [TestCase(0.0, 800.0)]  // -20%
    [TestCase(0.5, 1000.0)] //   0%
    [TestCase(1.0, 1200.0)] // +20%
    public void GetDelay_WithJitter_AppliesSymmetricOffset(double randomSample, double expectedMs)
    {
        var calculator = new BackoffCalculator(
            initialDelay: TimeSpan.FromSeconds(1),
            maxDelay: TimeSpan.FromSeconds(10),
            multiplier: 1.5,
            jitterFactor: 0.2,
            random: new FixedRandom(randomSample));

        var delay = calculator.GetDelay(1);

        Assert.That(delay.TotalMilliseconds, Is.EqualTo(expectedMs).Within(1e-6));
    }

    [Test]
    public void GetDelay_WithSmallMultiplier_ContinuesGrowingBeforeMaxDelay()
    {
        var calculator = new BackoffCalculator(
            initialDelay: TimeSpan.FromMilliseconds(250),
            maxDelay: TimeSpan.FromSeconds(10),
            multiplier: 1.01,
            jitterFactor: 0.0);

        var attempt31 = calculator.GetDelay(31).TotalMilliseconds;
        var attempt32 = calculator.GetDelay(32).TotalMilliseconds;

        Assert.That(attempt32, Is.GreaterThan(attempt31));
    }

    [Test]
    public void GetDelay_WithMultiplierOne_RemainsAtInitialDelay()
    {
        var calculator = new BackoffCalculator(
            initialDelay: TimeSpan.FromMilliseconds(250),
            maxDelay: TimeSpan.FromSeconds(10),
            multiplier: 1.0,
            jitterFactor: 0.0);

        Assert.That(calculator.GetDelay(1), Is.EqualTo(TimeSpan.FromMilliseconds(250)));
        Assert.That(calculator.GetDelay(100), Is.EqualTo(TimeSpan.FromMilliseconds(250)));
    }

    [Test]
    public void GetDelay_BeyondThreshold_RemainsAtMaxDelay()
    {
        var calculator = new BackoffCalculator(
            initialDelay: TimeSpan.FromMilliseconds(250),
            maxDelay: TimeSpan.FromSeconds(10),
            multiplier: 1.01,
            jitterFactor: 0.0);

        var attempt1000 = calculator.GetDelay(1000);
        var attemptIntMax = calculator.GetDelay(int.MaxValue);

        Assert.That(attempt1000, Is.EqualTo(TimeSpan.FromSeconds(10)));
        Assert.That(attemptIntMax, Is.EqualTo(TimeSpan.FromSeconds(10)));
    }

    [Test]
    public void GetDelay_WithPositiveJitterOnMaxDelay_ClampsToMaxDelay()
    {
        var maxDelay = TimeSpan.FromSeconds(10);
        var calculator = new BackoffCalculator(
            initialDelay: maxDelay,
            maxDelay: maxDelay,
            jitterFactor: 0.2,
            random: new FixedRandom(1.0));

        var delay = calculator.GetDelay(1);

        Assert.That(delay, Is.EqualTo(maxDelay));
    }
}
