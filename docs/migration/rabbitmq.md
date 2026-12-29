# Upgrading the RabbitMQ transport to RabbitMQ.Client 7.3

`MessageTransit.RabbitMQ` depends on RabbitMQ.Client 7.3.1. An application that references RabbitMQ.Client directly must move that reference to 7.3.1 or later as well, because NuGet resolves one version per application and a lower direct reference is reported as a package downgrade.

The MessageTransit API, the broker topology and the message format are unchanged, so both versions can run side by side during a rolling deployment.

## Operations no longer hang after a lost connection

With RabbitMQ.Client 7.2, operations that waited for their turn on a channel could wait forever when the connection was lost, even after their cancellation token was canceled. A receive endpoint that was declaring its topology at that moment could stop consuming until the application restarted, and concurrent calls to `Send` or `Publish` might never return. These operations now fail, and MessageTransit reconnects and retries them.

A consumer that is still running when the connection is lost no longer keeps the other receive endpoints, `Send` and `Publish` from reconnecting. The receive endpoint of that consumer resumes once the consumer has completed.

One limit of RabbitMQ.Client remains. When the broker closes only the channel of a running consumer, for example because of its `consumer_timeout`, the client stops reading from the connection until that consumer has completed. Other operations on the connection wait, and can fail with a timeout, until then or until the client closes the connection because of missing heartbeats, which takes up to four heartbeat intervals. RabbitMQ.Client 7.2 behaves the same way.

## Queue and send behavior

A receive endpoint evaluates `PurgeOnStartup` once when the queue is first inspected. Reconnecting preserves waiting messages, even after an empty start or a lost purge response. Applications that relied on reconnects to empty a queue should manage that explicitly.

When sending with `SetAwaitAck(false)`, the transport still reports or retries failures already returned by the client. A pending confirmation does not block the send. A `ChannelClosedException` from a `PostSend` observer no longer causes the transport to republish a confirmed message.

## Custom middleware

Keep the handle returned by `await context.OneTimeSetup<T>(...)` if your filter needs to call `Evict()`. Looking it up with `TryGetPayload<OneTimeContext<T>>` no longer returns the handle. Each successful setup has its own handle, so a late failure cannot evict a newer setup.

## Changes that come from RabbitMQ.Client 7.3

The [RabbitMQ.Client releases](https://github.com/rabbitmq/rabbitmq-dotnet-client/releases) describe every change, including the security fixes in 7.3.0. RabbitMQ.Client 7.2 no longer receives security fixes. These are the changes an application may notice:

| Change in RabbitMQ.Client 7.3 | Effect on the transport | What to do |
| --- | --- | --- |
| An endpoint without TLS uses the TLS options of the connection factory when the factory has TLS enabled. | None for hosts and cluster nodes configured through MessageTransit, which already use the TLS options of the host. | A custom `IRabbitMqEndpointResolver` that returns endpoints without TLS now connects with TLS when the host uses `UseSsl`. Check that those endpoints accept TLS connections. |
| Assigning an `amqps://` URI to `ConnectionFactory.Uri` copies the existing TLS options. An `amqp://` URI throws if TLS is already enabled. | When `OnRefreshConnectionFactory` sets an `amqps://` URI, the factory and the built-in cluster resolver check the issuer and server name by default. Client certificates and explicit `UseSsl` settings carry over. Cluster nodes also pick up changes to server certificate validation made directly on `factory.Ssl`. Changing credentials alone preserves the current policy. | Configure intentional certificate policy exceptions with `UseSsl` and `AllowPolicyErrors`. Setting the same exceptions as the client defaults only in a replacement `SslOption` does not preserve them across refreshes. Custom resolvers control TLS on their own TLS-enabled endpoints. |
| `IChannel` has four new members. | None. | Implement them in classes that implement `IChannel`, such as test doubles and decorators. |
| The spans that RabbitMQ.Client creates have different names, kinds and attributes, and failed operations are marked as errors. Consumers no longer inherit the span that was active when their channel was created. | The names, kinds and attributes of the spans that MessageTransit creates are unchanged. The receive span of a message without trace headers is now a root span instead of a child of the span that was active when the endpoint started. | Update dashboards and alerts that use spans from the `RabbitMQ.Client` activity sources. |

## Regression coverage

The [RabbitMQ integration tests](https://github.com/JacobChwastek/MessageTransit/tree/master/tests/MessageTransit.RabbitMqTransport.IntegrationTests) run against a RabbitMQ broker. They cover declarations and publishes that wait for a channel when the connection is lost, consumers whose channel closes before they are ready, sending, declaring and consuming while a consumer is still running on the lost connection, and sending and receiving again after the broker closes every connection.
