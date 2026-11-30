namespace MessageTransit.Tests.ContainerTests.Common_Tests;

using System;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;


[TestFixture]
public class Configuring_a_typed_bus_that_fails
{
    [Test]
    public void Should_throw_the_exception_of_the_configuration_callback()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddMessageTransit<IConfigurationFailureBus>(_ => throw new InvalidOperationException("The bus configuration failed")));

        Assert.That(exception.Message, Is.EqualTo("The bus configuration failed"));
    }

    [Test]
    public void Should_throw_a_configuration_exception_when_the_bus_is_added_twice()
    {
        var services = new ServiceCollection();

        services.AddMessageTransit<IConfigurationFailureBus>(x => x.UsingInMemory());

        Assert.That(() => services.AddMessageTransit<IConfigurationFailureBus>(x => x.UsingInMemory()), Throws.TypeOf<ConfigurationException>());
    }
}


public interface IConfigurationFailureBus : IBus
{
}
