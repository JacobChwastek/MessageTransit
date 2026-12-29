#nullable enable
namespace MessageTransit.RabbitMqTransport.Configuration;

using System;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Metadata;
using RabbitMQ.Client;


class ConfigurationHostSettings : RabbitMqHostSettings
{
    internal const SslProtocols DefaultSslProtocols = SslProtocols.Tls12;

    readonly ConfigurationBatchSettings _batchSettings;
    readonly Lazy<Uri> _hostAddress;

    public ConfigurationHostSettings()
    {
        var defaultOptions = new SslOption();
        SslProtocol = DefaultSslProtocols;

        AcceptablePolicyErrors = defaultOptions.AcceptablePolicyErrors | SslPolicyErrors.RemoteCertificateChainErrors;

        PublisherConfirmation = true;

        _batchSettings = new ConfigurationBatchSettings();

        RequestedConnectionTimeout = TimeSpan.FromSeconds(10);
        ContinuationTimeout = TimeSpan.FromSeconds(20);

        ClientProvidedName = HostMetadataCache.Host.ProcessName;

        _hostAddress = new Lazy<Uri>(FormatHostAddress);
    }

    public RefreshConnectionFactoryCallback? OnRefreshConnectionFactory { get; set; }

    public string? Host { get; set; }
    public int Port { get; set; }
    public string? VirtualHost { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public TimeSpan Heartbeat { get; set; }
    public bool Ssl { get; set; }
    public SslProtocols SslProtocol { get; set; }
    public string? SslServerName { get; set; }
    public SslPolicyErrors AcceptablePolicyErrors { get; set; }
    public SslPolicyErrors ExplicitlyAllowedPolicyErrors { get; set; }
    public string? ClientCertificatePath { get; set; }
    public string? ClientCertificatePassphrase { get; set; }
    public X509Certificate? ClientCertificate { get; set; }
    public bool UseClientCertificateAsAuthenticationIdentity { get; set; }
    public LocalCertificateSelectionCallback? CertificateSelectionCallback { get; set; }
    public RemoteCertificateValidationCallback? CertificateValidationCallback { get; set; }
    public IRabbitMqEndpointResolver? EndpointResolver { get; set; }
    public string? ClientProvidedName { get; set; }
    public bool PublisherConfirmation { get; set; }
    public Uri HostAddress => _hostAddress.Value;
    public ushort RequestedChannelMax { get; set; }
    public TimeSpan RequestedConnectionTimeout { get; set; }

    public BatchSettings BatchSettings => _batchSettings;
    public TimeSpan ContinuationTimeout { get; set; }
    public uint? MaxMessageSize { get; set; }

    public ICredentialsProvider? CredentialsProvider { get; set; }
    public uint? RequestedFrameMax { get; set; }

    public async Task Refresh(ConnectionFactory connectionFactory)
    {
        if (OnRefreshConnectionFactory is not { } refresh)
            return;

        var hostErrors = AcceptablePolicyErrors;
        if (string.IsNullOrWhiteSpace(SslServerName))
            hostErrors |= SslPolicyErrors.RemoteCertificateNameMismatch;

        var ssl = connectionFactory.Ssl;
        var defaults = hostErrors & ~ExplicitlyAllowedPolicyErrors;
        try
        {
            await refresh(connectionFactory).ConfigureAwait(false);
        }
        finally
        {
            // RabbitMQ.Client 7.3 copies Ssl when a URI is assigned. Keep the host's compatibility exceptions
            // out of that copy, even if the callback fails and the next attempt reuses the factory.
            if (connectionFactory.Ssl is { Enabled: true } updated)
            {
                if (updated != ssl)
                    updated.AcceptablePolicyErrors &= ~defaults;

                // A TLS-enabled cluster endpoint takes precedence over the factory's TLS settings.
                if (Ssl && EndpointResolver is SequentialEndpointResolver cluster)
                    cluster.RefreshCertificateValidation(updated);
            }
        }
    }

    public void ConfigureBatch(Action<ConfigurationBatchSettings> configure)
    {
        configure?.Invoke(_batchSettings);
    }

    Uri FormatHostAddress()
    {
        return new RabbitMqHostAddress(Host, Port, VirtualHost);
    }


    public class ConfigurationBatchSettings : BatchSettings
    {
        public ConfigurationBatchSettings()
        {
            Enabled = false;
            MessageLimit = 100;
            SizeLimit = 64 * 1024;
            Timeout = TimeSpan.FromMilliseconds(1);
        }

        public bool Enabled { get; set; }
        public int MessageLimit { get; set; }
        public int SizeLimit { get; set; }
        public TimeSpan Timeout { get; set; }
    }
}
