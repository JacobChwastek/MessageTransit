namespace MessageTransit.RabbitMqTransport.Tests;

using System;
using System.Linq;
using System.Net.Security;
using System.Threading.Tasks;
using NUnit.Framework;
using RabbitMqTransport.Configuration;


[TestFixture]
public class Refreshing_the_RabbitMQ_connection_factory
{
    [Test]
    public async Task Should_validate_the_issuer_and_server_name_after_an_amqps_uri_is_assigned([Values] bool useSsl)
    {
        var host = new RabbitMqHostConfigurator("broker.test", "/");
        if (useSsl)
            host.UseSsl();

        host.OnRefreshConnectionFactory = async factory =>
        {
            await Task.Yield();
            factory.Uri = new Uri("amqps://broker.test/orders");
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await host.Settings.Refresh(connectionFactory);

            Assert.Multiple(() =>
            {
                Assert.That(connectionFactory.Ssl.Enabled, Is.True);
                Assert.That(connectionFactory.Ssl.ServerName, Is.EqualTo("broker.test"));
                Assert.That(connectionFactory.Ssl.AcceptablePolicyErrors, Is.EqualTo(SslPolicyErrors.None));
            });
        }
    }

    [Test]
    public async Task Should_keep_explicit_tls_settings_when_the_uri_is_assigned()
    {
        var host = new RabbitMqHostConfigurator("broker.test", "/");
        RemoteCertificateValidationCallback validate = (_, _, _, errors) => errors == SslPolicyErrors.None;
        host.UseSsl(ssl =>
        {
            ssl.ServerName = "cluster.test";
            ssl.CertificatePath = "client.pfx";
            ssl.CertificateValidationCallback = validate;
            ssl.AllowPolicyErrors(SslPolicyErrors.RemoteCertificateChainErrors);
        });
        host.OnRefreshConnectionFactory = factory =>
        {
            factory.Uri = new Uri("amqps://broker.test/orders");
            return Task.CompletedTask;
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        await host.Settings.Refresh(connectionFactory);

        Assert.Multiple(() =>
        {
            Assert.That(connectionFactory.Ssl.ServerName, Is.EqualTo("cluster.test"));
            Assert.That(connectionFactory.Ssl.CertPath, Is.EqualTo("client.pfx"));
            Assert.That(connectionFactory.Ssl.CertificateValidationCallback, Is.SameAs(validate));
            Assert.That(connectionFactory.Ssl.AcceptablePolicyErrors, Is.EqualTo(SslPolicyErrors.RemoteCertificateChainErrors));
        });
    }

    [Test]
    public async Task Should_keep_a_policy_exception_added_by_the_callback_on_later_attempts()
    {
        var host = new RabbitMqHostConfigurator("broker.test", "/");
        host.UseSsl();
        host.OnRefreshConnectionFactory = factory =>
        {
            factory.Uri = new Uri("amqps://broker.test/orders");
            factory.Ssl.AcceptablePolicyErrors |= SslPolicyErrors.RemoteCertificateNameMismatch;
            return Task.CompletedTask;
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        await host.Settings.Refresh(connectionFactory);
        await host.Settings.Refresh(connectionFactory);

        Assert.That(connectionFactory.Ssl.AcceptablePolicyErrors, Is.EqualTo(SslPolicyErrors.RemoteCertificateNameMismatch));
    }

    [Test]
    public async Task Should_apply_the_same_host_policy_on_every_refresh([Values] bool replaceOptions)
    {
        var host = new RabbitMqHostConfigurator("broker.test", "/");
        host.UseSsl();
        host.OnRefreshConnectionFactory = factory =>
        {
            if (replaceOptions)
                factory.Ssl = new RabbitMQ.Client.SslOption("broker.test", enabled: true);
            else
                factory.Uri = new Uri("amqps://broker.test/orders");

            factory.Ssl.AcceptablePolicyErrors |= SslPolicyErrors.RemoteCertificateChainErrors;

            return Task.CompletedTask;
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await host.Settings.Refresh(connectionFactory);

            Assert.That(connectionFactory.Ssl.AcceptablePolicyErrors, Is.EqualTo(SslPolicyErrors.None));
        }
    }

    [Test]
    public async Task Should_respect_stricter_checks_on_the_refreshed_cluster_factory([Values] bool replaceOptions)
    {
        var host = new RabbitMqHostConfigurator("cluster.test", "/");
        host.UseSsl(ssl => ssl.AllowPolicyErrors(SslPolicyErrors.RemoteCertificateChainErrors));
        host.UseCluster(cluster => cluster.Node("node.test"));
        host.OnRefreshConnectionFactory = factory =>
        {
            if (replaceOptions)
                factory.Uri = new Uri("amqps://cluster.test/orders");

            factory.Ssl.AcceptablePolicyErrors = SslPolicyErrors.None;

            return Task.CompletedTask;
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        await host.Settings.Refresh(connectionFactory);

        Assert.That(host.Settings.EndpointResolver.All().Single().Ssl.AcceptablePolicyErrors, Is.EqualTo(SslPolicyErrors.None));
    }

    [Test]
    public async Task Should_refresh_server_validation_on_each_cluster_node()
    {
        var host = new RabbitMqHostConfigurator("cluster.test", "/");
        host.UseSsl();
        host.UseCluster(cluster =>
        {
            cluster.Node("first.test");
            cluster.Node("second.test");
        });
        RemoteCertificateValidationCallback validate = (_, _, _, errors) => errors == SslPolicyErrors.None;
        host.OnRefreshConnectionFactory = factory =>
        {
            factory.Ssl.CertificateValidationCallback = validate;
            factory.Ssl.CheckCertificateRevocation = true;
            factory.Ssl.ServerName = "updated.test";
            return Task.CompletedTask;
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        await host.Settings.Refresh(connectionFactory);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var ssl = host.Settings.EndpointResolver.All().Single().Ssl;
            Assert.Multiple(() =>
            {
                Assert.That(ssl.CertificateValidationCallback, Is.SameAs(validate));
                Assert.That(ssl.CheckCertificateRevocation, Is.True);
                Assert.That(ssl.ServerName, Is.EqualTo("updated.test"));
            });
        }
    }

    [Test]
    public async Task Should_check_the_server_on_each_cluster_node_after_a_tls_uri_refresh([Values] bool allowChainErrors)
    {
        var host = new RabbitMqHostConfigurator("cluster.test", "/");
        host.UseSsl(ssl =>
        {
            if (allowChainErrors)
                ssl.AllowPolicyErrors(SslPolicyErrors.RemoteCertificateChainErrors);
        });
        host.UseCluster(cluster =>
        {
            cluster.Node("first.test");
            cluster.Node("second.test");
        });
        host.OnRefreshConnectionFactory = factory =>
        {
            factory.Uri = new Uri("amqps://cluster.test/orders");
            return Task.CompletedTask;
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        var expected = allowChainErrors ? SslPolicyErrors.RemoteCertificateChainErrors : SslPolicyErrors.None;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await host.Settings.Refresh(connectionFactory);

            var endpoint = host.Settings.EndpointResolver.All().Single();
            Assert.That(endpoint.Ssl.Enabled, Is.True);
            Assert.That(endpoint.Ssl.AcceptablePolicyErrors, Is.EqualTo(expected));
        }
    }

    [Test]
    public async Task Should_leave_the_host_policy_alone_when_only_credentials_change()
    {
        var host = new RabbitMqHostConfigurator("broker.test", "/");
        host.UseSsl();
        host.UseCluster(cluster => cluster.Node("broker.test"));
        host.OnRefreshConnectionFactory = factory =>
        {
            factory.UserName = "new-user";
            return Task.CompletedTask;
        };

        var connectionFactory = host.Settings.GetConnectionFactory();
        var original = connectionFactory.Ssl.AcceptablePolicyErrors;
        await host.Settings.Refresh(connectionFactory);

        Assert.That(connectionFactory.Ssl.AcceptablePolicyErrors, Is.EqualTo(original));
        Assert.That(host.Settings.EndpointResolver.All().Single().Ssl.AcceptablePolicyErrors, Is.EqualTo(original));
    }

    [Test]
    public async Task Should_keep_the_cached_factory_safe_after_a_failed_refresh()
    {
        var host = new RabbitMqHostConfigurator("broker.test", "/");
        host.OnRefreshConnectionFactory = factory =>
        {
            factory.Uri = new Uri("amqps://broker.test/orders");
            throw new InvalidOperationException();
        };
        var connectionFactory = host.Settings.GetConnectionFactory();
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.Settings.Refresh(connectionFactory));

        host.OnRefreshConnectionFactory = _ => Task.CompletedTask;
        await host.Settings.Refresh(connectionFactory);

        Assert.That(connectionFactory.Ssl.AcceptablePolicyErrors, Is.EqualTo(SslPolicyErrors.None));
    }
}
