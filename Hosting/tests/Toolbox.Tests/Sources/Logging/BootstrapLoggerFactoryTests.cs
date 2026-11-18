using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace Mis.Logging.Tests;

[TestFixture]
public class BootstrapLoggerFactoryTests
{
    [Test]
    public void CreateBootstrapLoggerFactory_ReturnsValidAndFunctionalLoggerFactory()
    {
        using var loggerFactory = BootstrapLoggerFactory.CreateBootstrapLoggerFactory();

        Assert.That(loggerFactory, Is.Not.Null);

        var logger = loggerFactory.CreateLogger<BootstrapLoggerFactoryTests>();
        Assert.That(logger, Is.Not.Null);

        Assert.DoesNotThrow(() => 
        {
            logger.LogInformation("Test de message de bootstrap.");
        });
    }
}