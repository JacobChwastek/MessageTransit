# Transactional Outbox

It is common that a service may need to combine database writes with publishing events and/or sending commands. And in this scenario, it is usually desirable to do this atomically in a transaction. However, message brokers typically do not participate in transactions. Even if a message broker did support transactions, it would require two-phase commit (2PC) which should be avoided whenever possible.

> The [in-memory outbox](in-memory-outbox.md) is reliable and fast, but it requires operations to be idempotent and events to be republished when a duplicate operation is detected. It also does not act as an _inbox_, so it does not provide exactly-once consumer behavior.

The Transactional Outbox has two main components:

- The **Bus Outbox** works within a container scope (such as the scope created for an ASP.NET Controller) and adds published and sent messages to the database, such as the specified `DbContext` with Entity Framework Core. Once the changes are saved, the messages are available to the delivery service which delivers them to the broker.

- The **Consumer Outbox** is a combination of an _inbox_ and an _outbox_. The _inbox_ is used to keep track of received messages to guarantee exactly-once consumer behavior. The _outbox_ is used to store published and sent messages until the consumer completes successfully. Once completed, the stored messages are delivered to the broker after which the received message is acknowledged. The Consumer Outbox works with all consumer types, including Consumers, Sagas, and Routing Slip Activities.

Either of these components can be used independently or both at the same time.

The transactional outbox is available for Entity Framework Core and MongoDB. The sections below use the Entity Framework Core names. With MongoDB, the `OutboxMessage`, `OutboxState`, and `InboxState` data is stored in collections instead of tables, and the outbox uses a MongoDB transaction instead of a `DbContext`.

### Bus Outbox Behavior

Normally when messages are published or sent they are delivered directly to the message broker:

![Delivery to Broker](../../assets/write-to-broker.png "Delivery to Broker")

When the bus outbox is configured, the scoped interfaces are replaced with versions that write to the outbox. Since `ISendEndpointProvider` and `IPublishEndpoint` are registered as scoped in the container, they are able to share the same scope as the `DbContext` used by the application. 

![Delivery to Outbox](../../assets/write-to-outbox.png "Delivery to Outbox")

Once the changes are saved in the `DbContext` (typically by the application calling `SaveChangesAsync`), the messages will be written to the database as part of the transaction and will be available to the delivery service.

The delivery service queries the `OutboxMessage` table for messages published or sent via the Bus Outbox, and attempts to deliver any messages found to the message broker.

![Delivery to Broker](../../assets/outbox-to-broker.png "Delivery to Broker")

The delivery service uses the _OutboxState_ table to ensure that messages are delivered to the broker in the order they were published/sent. The _OutboxState_ table is also used to lock messages so that multiple instances of the delivery service can coexist without conflict.

### Consumer Outbox Behavior

Normally, when messages are published or sent by a consumer or one of its dependencies they are delivered directly to the message broker:

![Regular Consumer Behavior](../../assets/consumer-regular.png "Regular Consumer Behavior")

When the outbox is configured, the behavior changes. As a message is received, the _inbox_ is used to lock the message by `MessageId`.

![Consumer Inbox](../../assets/consumer-inbox.png "Consumer Inbox")

When the consumer publishes or sends a message, instead of being delivered to the broker it is stored in the _OutboxMessage_ table.

![Inbox to Outbox](../../assets/inbox-outbox.png "Inbox to Outbox")

Once the consumer completes and the messages are saved to the outbox, those messages are delivered to the message broker in the order they were produced. 

![Deliver Outbox to Broker](../../assets/inbox-outbox-broker.png "Deliver Outbox to Broker")

If there are issues delivering the messages to the broker, message retry will continue to attempt message delivery.

For details on configuring the transactional outbox, refer to the [configuration](../configuration/middleware/outbox.md) section.
