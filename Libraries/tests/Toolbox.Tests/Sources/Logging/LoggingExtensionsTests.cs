using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;

namespace Mis.Logging.Tests;

[TestFixture]
public class LoggingExtensionsTests
{
    [Test]
    public void AddLoggerFactory_RegistersLoggerFactoryProviderAsSingleton()
    {
        var services = new ServiceCollection();
        var loggingBuilder = Substitute.For<ILoggingBuilder>();
        
        loggingBuilder.Services.Returns(services);

        var innerLoggerFactory = Substitute.For<ILoggerFactory>();

        var returnedBuilder = loggingBuilder.AddLoggerFactory(innerLoggerFactory);

        Assert.That(returnedBuilder, Is.SameAs(loggingBuilder));

        var serviceDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(ILoggerProvider));
        Assert.That(serviceDescriptor, Is.Not.Null);
        
        Assert.That(serviceDescriptor!.Lifetime, Is.EqualTo(ServiceLifetime.Singleton));

        var provider = serviceDescriptor.ImplementationFactory!(Substitute.For<IServiceProvider>());
        Assert.That(provider, Is.TypeOf<LoggerFactoryProvider>());
    }
}