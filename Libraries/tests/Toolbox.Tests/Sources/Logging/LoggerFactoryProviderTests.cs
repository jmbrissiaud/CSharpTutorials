using System;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;

namespace Mis.Logging.Tests;

[TestFixture]
public class LoggerFactoryProviderTests
{
    [Test]
    public void Constructor_WithNullLoggerFactory_ThrowsArgumentNullException()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => new LoggerFactoryProvider(null!));
        Assert.That(ex!.ParamName, Is.EqualTo("innerLoggerFactory"));
    }

    [Test]
    public void CreateLogger_DelegatesToInnerLoggerFactoryWithCategoryName()
    {
        // Arrange
        var innerLoggerFactory = Substitute.For<ILoggerFactory>();
        var expectedLogger = Substitute.For<ILogger>();
        const string categoryName = "TestCategory";

        innerLoggerFactory.CreateLogger(categoryName).Returns(expectedLogger);

        var sut = new LoggerFactoryProvider(innerLoggerFactory);

        // Act
        var actualLogger = sut.CreateLogger(categoryName);

        // Assert
        Assert.That(actualLogger, Is.SameAs(expectedLogger));
        innerLoggerFactory.Received(1).CreateLogger(categoryName);
    }

    [Test]
    public void Dispose_DoesNotThrowException()
    {
        // Arrange
        var innerLoggerFactory = Substitute.For<ILoggerFactory>();
        var sut = new LoggerFactoryProvider(innerLoggerFactory);

        // Act & Assert
        Assert.DoesNotThrow(() => sut.Dispose());
    }
}
