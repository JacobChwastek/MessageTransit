namespace MessageTransit.Testing.Containers;

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Docker.DotNet;
using DotNet.Testcontainers.Containers;
using NUnit.Framework;


/// <summary>
/// A container that starts on first use and is shared by every test in the run
/// </summary>
public sealed class SharedContainer<TContainer>
    where TContainer : IContainer
{
    readonly Lazy<Task<TContainer>> _container;

    public SharedContainer(Func<TContainer> build)
        : this(build, [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)])
    {
    }

    /// <summary>
    /// Starts the container again after each delay while its image cannot be pulled
    /// </summary>
    public SharedContainer(Func<TContainer> build, TimeSpan[] retryDelays)
    {
        _container = new Lazy<Task<TContainer>>(async () =>
        {
            var container = build();
            SharedContainers.Track(container);

            for (var index = 0; index < retryDelays.Length; index++)
            {
                var delay = retryDelays[index];
                try
                {
                    await container.StartAsync().ConfigureAwait(false);
                    return container;
                }
                catch (DockerApiException exception) when (IsTransientImagePullFailure(container, exception))
                {
                    TestContext.Progress.WriteLine(
                        $"Image pull failed (HTTP {(int)exception.StatusCode}). Retry {index + 1}/{retryDelays.Length} in {delay.TotalSeconds:0} s.");
                }

                await Task.Delay(delay).ConfigureAwait(false);
            }

            await container.StartAsync().ConfigureAwait(false);
            return container;
        });
    }

    /// <summary>
    /// The started container; the first access starts it
    /// </summary>
    public TContainer Instance => _container.Value.GetAwaiter().GetResult();

    public string Hostname => Instance.Hostname;

    /// <summary>
    /// Starts the container now, for suites that connect to fixed host ports without reading the container
    /// </summary>
    public void Start()
    {
        _ = Instance;
    }

    public ushort Port(int containerPort)
    {
        return Instance.GetMappedPublicPort(containerPort);
    }

    /// <summary>
    /// State remains undefined until the first inspection succeeds, even if Docker has already created a container.
    /// Retry a missing image or a transient error identified as a registry request.
    /// </summary>
    static bool IsTransientImagePullFailure(TContainer container, DockerApiException exception)
    {
        if (container.State != TestcontainersStates.Undefined)
            return false;

        if (exception is DockerImageNotFoundException)
            return true;

        if ((int)exception.StatusCode is not (408 or 429 or >= 500 and < 600) || exception.ResponseBody is not { } body)
            return false;

        var response = GetDockerMessage(body);

        // Docker can wrap a registry's access error or missing manifest in an HTTP 500 response.
        if (response.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
            || response.Contains("forbidden", StringComparison.OrdinalIgnoreCase)
            || response.Contains("access denied", StringComparison.OrdinalIgnoreCase)
            || response.Contains("manifest unknown", StringComparison.OrdinalIgnoreCase)
            || response.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return false;

        // Docker can also report the registry's status without the manifest URL.
        if (exception.StatusCode == HttpStatusCode.TooManyRequests
            && response.StartsWith("toomanyrequests:", StringComparison.OrdinalIgnoreCase))
            return true;

        if (exception.StatusCode == HttpStatusCode.InternalServerError
            && response.StartsWith("received unexpected HTTP status: 5", StringComparison.OrdinalIgnoreCase))
            return true;

        return response.Contains("failed to resolve reference", StringComparison.OrdinalIgnoreCase)
            || response.Contains("registry response", StringComparison.OrdinalIgnoreCase)
            || (response.Contains("/v2/", StringComparison.OrdinalIgnoreCase) && response.Contains("/manifests/", StringComparison.OrdinalIgnoreCase));
    }

    static string GetDockerMessage(string body)
    {
        if (!body.AsSpan().TrimStart().StartsWith("{"))
            return body;

        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                ? message.GetString()
                : string.Empty;
        }
        catch (JsonException)
        {
            // An incomplete response does not identify a retryable pull failure.
            return string.Empty;
        }
    }
}


/// <summary>
/// Removes every container and network created during the test run, newest first
/// </summary>
public static class SharedContainers
{
    static readonly ConcurrentStack<IAsyncDisposable> Created = new();

    public static void Track(IAsyncDisposable resource)
    {
        Created.Push(resource);
    }

    public static async Task DisposeAsync()
    {
        while (Created.TryPop(out var resource))
            await resource.DisposeAsync().ConfigureAwait(false);
    }
}
