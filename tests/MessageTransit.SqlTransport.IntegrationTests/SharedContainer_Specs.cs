namespace MessageTransit.DbTransport.Tests;

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Docker.DotNet;
using Docker.DotNet.Models;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using NUnit.Framework;


[TestFixture]
public class Starting_a_shared_container
{
    [Test]
    public void Should_start_again_when_the_image_is_missing()
    {
        var container = new StubContainer(attempt => attempt < 3 ? ImageNotFound() : null);
        var shared = new SharedContainer<StubContainer>(() => container, [TimeSpan.Zero, TimeSpan.Zero]);

        Assert.Multiple(() =>
        {
            Assert.That(shared.Instance, Is.SameAs(container));
            Assert.That(container.StartCount, Is.EqualTo(3));
        });
    }

    [TestCase(HttpStatusCode.TooManyRequests, """{"message":"toomanyrequests: You have reached your unauthenticated pull rate limit."}""")]
    [TestCase(HttpStatusCode.InternalServerError, """{"message":"received unexpected HTTP status: 502 Bad Gateway"}""")]
    [TestCase(HttpStatusCode.InternalServerError, """{ "message": "received unexpected HTTP status: 503 Service Unavailable" }""")]
    [TestCase(HttpStatusCode.InternalServerError, "failed to resolve reference: unexpected status 502 Bad Gateway")]
    [TestCase(HttpStatusCode.BadGateway, "registry response for https://registry.invalid/manifest")]
    [TestCase(HttpStatusCode.TooManyRequests, "GET https://registry.invalid/v2/postgres/manifests/17.10: too many requests")]
    public void Should_start_again_when_the_registry_fails_before_the_pull_starts(HttpStatusCode status, string response)
    {
        var container = new StubContainer(attempt => attempt < 3 ? new DockerApiException(status, response) : null);
        var shared = new SharedContainer<StubContainer>(() => container, [TimeSpan.Zero, TimeSpan.Zero]);

        Assert.Multiple(() =>
        {
            Assert.That(shared.Instance, Is.SameAs(container));
            Assert.That(container.StartCount, Is.EqualTo(3));
        });
    }

    [Test]
    public void Should_report_the_missing_image_after_the_last_attempt()
    {
        var container = new StubContainer(_ => ImageNotFound());
        var shared = new SharedContainer<StubContainer>(() => container, [TimeSpan.Zero, TimeSpan.Zero]);

        Assert.Multiple(() =>
        {
            Assert.That(() => shared.Instance, Throws.TypeOf<DockerImageNotFoundException>());
            Assert.That(() => shared.Instance, Throws.TypeOf<DockerImageNotFoundException>(), "The next test must not wait for the image again");
            Assert.That(container.StartCount, Is.EqualTo(3));
        });
    }

    [TestCase("""{"message":"received unexpected HTTP status: 502 Bad Gateway"}""")]
    [TestCase("port is already allocated")]
    [TestCase("failed to resolve reference: unexpected status 502 Bad Gateway")]
    public void Should_not_start_again_when_the_created_container_fails(string response)
    {
        var container = new StubContainer(_ => new DockerApiException(HttpStatusCode.InternalServerError, response))
        {
            State = TestcontainersStates.Created
        };
        var shared = new SharedContainer<StubContainer>(() => container, [TimeSpan.Zero, TimeSpan.Zero]);

        Assert.Multiple(() =>
        {
            Assert.That(() => shared.Instance, Throws.TypeOf<DockerApiException>());
            Assert.That(container.StartCount, Is.EqualTo(1));
        });
    }

    [TestCase(HttpStatusCode.BadRequest, "invalid reference format")]
    [TestCase(HttpStatusCode.Forbidden, "failed to resolve reference: access denied")]
    [TestCase(HttpStatusCode.InternalServerError, "failed to resolve reference: unexpected status from HEAD request: 403 Forbidden")]
    [TestCase(HttpStatusCode.InternalServerError, "failed to resolve reference: artifact does not exist: manifest unknown")]
    [TestCase(HttpStatusCode.InternalServerError, "failed to resolve reference: pull access denied")]
    [TestCase(HttpStatusCode.InternalServerError, "registry response for https://registry.invalid/v2/postgres/manifests/17.10: 401 Unauthorized")]
    [TestCase(HttpStatusCode.BadGateway, "failed to resolve reference: image not found")]
    [TestCase(HttpStatusCode.InternalServerError, "mkdir /var/lib/docker/containers: no space left on device")]
    [TestCase(HttpStatusCode.InternalServerError, "container inspect failed")]
    [TestCase(HttpStatusCode.TooManyRequests, "Too Many Requests")]
    [TestCase(HttpStatusCode.InternalServerError, """{"message":"received unexpected HTTP status: 400 Bad Request"}""")]
    [TestCase(HttpStatusCode.InternalServerError, """{"message":"container inspect failed: received unexpected HTTP status: 502 Bad Gateway"}""")]
    [TestCase(HttpStatusCode.InternalServerError, """{"message":"container inspect failed","details":"registry response"}""")]
    [TestCase(HttpStatusCode.InternalServerError, """{"message":"received unexpected HTTP status: 502""")]
    [TestCase(HttpStatusCode.BadGateway, "Bad Gateway")]
    public void Should_not_retry_an_unrelated_or_permanent_error_before_the_state_is_known(HttpStatusCode status, string response)
    {
        var container = new StubContainer(_ => new DockerApiException(status, response));
        var shared = new SharedContainer<StubContainer>(() => container, [TimeSpan.Zero, TimeSpan.Zero]);

        Assert.Multiple(() =>
        {
            Assert.That(() => shared.Instance, Throws.TypeOf<DockerApiException>());
            Assert.That(container.StartCount, Is.EqualTo(1));
        });
    }

    static DockerImageNotFoundException ImageNotFound()
    {
        return new DockerImageNotFoundException(HttpStatusCode.NotFound, "No such image: postgres:17.10");
    }


    /// <summary>
    /// Fails to start as told and never calls Docker
    /// </summary>
    sealed class StubContainer(Func<int, Exception> getFailure) : DockerContainer(new ContainerConfiguration(
        new ResourceConfiguration<CreateContainerParameters>(new DockerEndpointAuthenticationConfiguration(new Uri("tcp://localhost:2375"))))), IContainer
    {
        public new TestcontainersStates State { get; init; } = TestcontainersStates.Undefined;

        public int StartCount { get; private set; }

        public override Task StartAsync(CancellationToken ct = default)
        {
            var failure = getFailure(++StartCount);

            return failure == null ? Task.CompletedTask : Task.FromException(failure);
        }
    }
}
