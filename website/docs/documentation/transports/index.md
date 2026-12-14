# Transports

A transport connects the bus to a message broker or database, which stores messages and delivers them to receive endpoints. Each bus uses one transport. MessageTransit supports the following transports:

- [RabbitMQ](rabbitmq.md), in the `MessageTransit.RabbitMQ` package
- [Azure Service Bus](azure-service-bus.md), in the `MessageTransit.Azure.ServiceBus.Core` package, which is not yet published on NuGet.org
- [Amazon SQS](amazon-sqs.md), which uses Amazon SNS topics for publishing, in the `MessageTransit.AmazonSQS` package
- [ActiveMQ](activemq.md), in the `MessageTransit.ActiveMQ` package
- [PostgreSQL and SQL Server](sql.md), in the `MessageTransit.SqlTransport.PostgreSQL` and `MessageTransit.SqlTransport.SqlServer` packages
- [In memory](in-memory.md), included in the `MessageTransit` package, for tests and single-process applications

Riders connect a bus to event streaming platforms in addition to its transport. The [Kafka](kafka.md) rider is in the `MessageTransit.Kafka` package, and the [Azure Event Hubs](../configuration/transports/azure-event-hub.md) rider is in the `MessageTransit.EventHub` package. See [Riders](../concepts/riders.md) for how riders work.

Each page in this section describes a transport and how MessageTransit uses it. Except for the in-memory transport, each transport and rider also has a page under Configuration > Transports that describes its configuration.
