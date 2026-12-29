namespace MessageTransit.RabbitMqTransport;

using System;
using System.Collections.Generic;
using System.Net.Security;
using System.Threading;
using Configuration;
using RabbitMQ.Client;


public class SequentialEndpointResolver : IRabbitMqEndpointResolver
{
    readonly ClusterNode[] _nodes;
    readonly RabbitMqHostSettings _settings;
    CertificateValidation _validation;
    ClusterNode _lastNode;
    int _nextHostIndex;

    public SequentialEndpointResolver(ClusterNode[] nodes, RabbitMqHostSettings settings)
    {
        if (nodes == null)
            throw new ArgumentNullException(nameof(nodes));
        if (nodes.Length == 0)
            throw new ArgumentException("At least one cluster node must be specified", nameof(nodes));

        _nodes = nodes;
        _settings = settings;
        _nextHostIndex = 0;
    }

    public ClusterNode LastHost => _lastNode;

    internal void RefreshCertificateValidation(SslOption options)
    {
        _validation = new CertificateValidation(options.AcceptablePolicyErrors, options.CertificateValidationCallback,
            options.CheckCertificateRevocation, options.ServerName);
    }

    public IEnumerable<AmqpTcpEndpoint> All()
    {
        _lastNode = _nodes[_nextHostIndex % _nodes.Length];

        var hostName = _lastNode.HostName;
        var port = _lastNode.Port ?? _settings.Port;

        Interlocked.Increment(ref _nextHostIndex);

        LogContext.Debug?.Log("Returning next host: {Host}:{Port}", hostName, port);

        var endpoint = new AmqpTcpEndpoint(hostName, port);

        _settings.ApplySslOptions(endpoint.Ssl);
        if (_validation is { } validation)
        {
            endpoint.Ssl.AcceptablePolicyErrors &= validation.AcceptablePolicyErrors;
            endpoint.Ssl.CertificateValidationCallback = validation.Callback;
            endpoint.Ssl.CheckCertificateRevocation = validation.CheckRevocation;
            endpoint.Ssl.ServerName = validation.ServerName;
        }

        yield return endpoint;
    }


    sealed record CertificateValidation(SslPolicyErrors AcceptablePolicyErrors, RemoteCertificateValidationCallback Callback, bool CheckRevocation,
        string ServerName);
}
