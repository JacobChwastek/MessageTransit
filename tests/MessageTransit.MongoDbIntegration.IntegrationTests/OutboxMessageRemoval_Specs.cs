namespace MessageTransit.MongoDbIntegration.Tests;

using System;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using NUnit.Framework;
using Outbox;
using TestFramework;
using TestFramework.Messages;
using Transports;


[TestFixture]
public class Removing_a_delivered_message_from_the_bus_outbox
{
    [Test]
    public async Task Should_keep_an_undelivered_message_with_the_same_message_id([Values] bool undeliveredFirst)
    {
        // a delete by MessageId alone usually removes the message stored first, so only one order loses the undelivered message
        await using var provider = TypedBusOutbox.BuildTypedOnlyHost();
        await TypedBusOutbox.ClearOutbox(provider);

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        var messageId = NewId.NextGuid();
        var undelivered = NewId.NextGuid();
        var delivered = NewId.NextGuid();

        var failure = new FailSending(undelivered);
        provider.GetRequiredService<IBusInstance<IFirstOutboxBus>>().BusControl.ConnectSendObserver(failure);

        await Publish(provider, messageId, undeliveredFirst ? undelivered : delivered);
        await Publish(provider, messageId, undeliveredFirst ? delivered : undelivered);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            Assert.That(await consumptions.WaitFor(delivered, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));
            await WaitUntilRemoved(provider, x => x.CorrelationId == delivered);
            await failure.Failed.WaitAsync(TypedBusOutbox.PositiveWait);

            Assert.That(await Count(provider, x => x.CorrelationId == undelivered), Is.EqualTo(1));

            failure.Stop();

            Assert.That(await consumptions.WaitFor(undelivered, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));
            await TypedBusOutbox.AssertOutboxDrained(provider);
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_keep_the_other_document_when_two_messages_in_one_batch_share_a_message_id()
    {
        var interceptor = new CommitInterceptor();
        await using var provider = TypedBusOutbox.BuildTypedOnlyHost(configureBusOutbox: bo => bo.MessageDeliveryLimit = 1,
            configureServices: services => services.AddScoped<MongoDbContext>(sp =>
                new InterceptedMongoDbContext(ActivatorUtilities.CreateInstance<TransactionMongoDbContext>(sp), interceptor)));
        await TypedBusOutbox.ClearOutbox(provider);

        var pending = NewId.NextGuid();
        var delivered = NewId.NextGuid();
        await Publish(provider, NewId.NextGuid(), pending, delivered);

        var messages = provider.GetRequiredService<IMongoCollection<OutboxMessage>>();
        var batch = await messages.Find(Builders<OutboxMessage>.Filter.Empty).ToListAsync();
        var first = batch.Single(x => x.CorrelationId == pending);
        var second = batch.Single(x => x.CorrelationId == delivered);
        Assert.That(first.OutboxId, Is.EqualTo(second.OutboxId));
        Assert.That(first.MessageId, Is.EqualTo(second.MessageId));

        // Deliver the second insert first so deleting the first match in the batch would lose the pending document.
        await messages.UpdateOneAsync(x => x.Id == first.Id, Builders<OutboxMessage>.Update.Set(x => x.SequenceNumber, second.SequenceNumber + 1));

        // Stop at the first delivery commit, before the next delivery or the final batch cleanup.
        var worker = provider.GetServices<IHostedService>().OfType<MongoDbBusOutboxDeliveryService<IFirstOutboxBus>>().Single();
        var stopping = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        interceptor.BeforeCommit(2, () => stopping.TrySetResult(worker.StopAsync(CancellationToken.None)));

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var consumptions = provider.GetRequiredService<OutboxConsumptions>();
            Assert.That(await consumptions.WaitFor(delivered, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));
            await stopping.Task.Unwrap().WaitAsync(TypedBusOutbox.PositiveWait);

            var remaining = await messages.Find(Builders<OutboxMessage>.Filter.Empty).SingleAsync();
            Assert.That(remaining.Id, Is.EqualTo(first.Id));
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_keep_a_consumer_outbox_message_with_the_same_message_id()
    {
        await using var provider = TypedBusOutbox.BuildTypedOnlyHost();
        await TypedBusOutbox.ClearOutbox(provider);

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        var messageId = NewId.NextGuid();
        var inboxMessageId = NewId.NextGuid();
        var delivered = NewId.NextGuid();

        await AddConsumerOutboxMessage(provider, inboxMessageId, messageId);
        await Publish(provider, messageId, delivered);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            Assert.That(await consumptions.WaitFor(delivered, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));
            await WaitUntilRemoved(provider, x => x.CorrelationId == delivered);

            Assert.That(await Count(provider, x => x.InboxMessageId == inboxMessageId), Is.EqualTo(1));
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    static async Task Publish(IServiceProvider provider, Guid messageId, params Guid[] correlationIds)
    {
        await using var scope = provider.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();
        var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

        await dbContext.BeginTransaction(CancellationToken.None);
        foreach (var correlationId in correlationIds)
            await publishEndpoint.Publish(new PingMessage(correlationId), x => x.MessageId = messageId);
        await dbContext.CommitTransaction(CancellationToken.None);
    }

    static async Task AddConsumerOutboxMessage(IServiceProvider provider, Guid inboxMessageId, Guid messageId)
    {
        await using var scope = provider.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<MongoDbContext>().GetCollection<OutboxMessage>().InsertOne(new OutboxMessage
        {
            InboxMessageId = inboxMessageId,
            InboxConsumerId = NewId.NextGuid(),
            MessageId = messageId,
            SequenceNumber = 1,
            ContentType = "application/vnd.messagetransit+json",
            MessageType = MessageUrn.ForTypeString<PingMessage>(),
            Body = "{}"
        }, CancellationToken.None);
    }

    static async Task WaitUntilRemoved(IServiceProvider provider, Expression<Func<OutboxMessage, bool>> filter)
    {
        var deadline = DateTime.UtcNow + TypedBusOutbox.PositiveWait;

        while (await Count(provider, filter) > 0)
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "The delivered message is still in the outbox");

            await Task.Delay(100);
        }
    }

    static async Task<long> Count(IServiceProvider provider, Expression<Func<OutboxMessage, bool>> filter)
    {
        await using var scope = provider.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<MongoDbContext>().GetCollection<OutboxMessage>()
            .Find(Builders<OutboxMessage>.Filter.Where(filter)).CountDocumentsAsync();
    }


    /// <summary>
    /// Fails every send of one message until stopped
    /// </summary>
    class FailSending(Guid correlationId) : ISendObserver
    {
        readonly TaskCompletionSource _failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        volatile bool _stopped;

        /// <summary>
        /// Completes when the message failed for the first time
        /// </summary>
        public Task Failed => _failed.Task;

        public Task PreSend<T>(SendContext<T> context)
            where T : class
        {
            if (_stopped || context.CorrelationId != correlationId)
                return Task.CompletedTask;

            _failed.TrySetResult();

            throw new IntentionalTestException("The message must stay in the outbox");
        }

        public Task PostSend<T>(SendContext<T> context)
            where T : class
        {
            return Task.CompletedTask;
        }

        public Task SendFault<T>(SendContext<T> context, Exception exception)
            where T : class
        {
            return Task.CompletedTask;
        }

        public void Stop()
        {
            _stopped = true;
        }
    }
}
