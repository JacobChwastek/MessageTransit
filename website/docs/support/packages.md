---
title: NuGet Packages
---

# NuGet Packages

MessageTransit is distributed as [NuGet](https://www.nuget.org/) packages. Every package in a release shares one version, so use the same version for all MessageTransit packages in an application.

A few packages are built from source but not yet published on NuGet.org; they are marked below. To use one of them, build the packages from source as described in the [repository README](https://github.com/JacobChwastek/MessageTransit#build-source-and-local-packages).

## Packages

* [MessageTransit](https://nuget.org/packages/MessageTransit/)
* [MessageTransit.Abstractions](https://nuget.org/packages/MessageTransit.Abstractions/)

### Transports

* [MessageTransit.ActiveMQ](https://nuget.org/packages/MessageTransit.ActiveMQ/)
* [MessageTransit.AmazonSQS](https://nuget.org/packages/MessageTransit.AmazonSQS/)
* MessageTransit.Azure.ServiceBus.Core (not yet published)
    * MessageTransit.WebJobs.ServiceBus (not yet published)
    * MessageTransit.WebJobs.EventHubs (not yet published)
* [MessageTransit.RabbitMQ](https://nuget.org/packages/MessageTransit.RabbitMQ/)
* [MessageTransit.SqlTransport.PostgreSQL](https://nuget.org/packages/MessageTransit.SqlTransport.PostgreSQL/)
* [MessageTransit.SqlTransport.SqlServer](https://nuget.org/packages/MessageTransit.SqlTransport.SqlServer/)
* **Riders**
    * [MessageTransit.EventHub](https://nuget.org/packages/MessageTransit.EventHub/)
    * [MessageTransit.Kafka](https://nuget.org/packages/MessageTransit.Kafka/)

### Saga Persistence

* MessageTransit.Azure.Cosmos (not yet published)
* [MessageTransit.Azure.Cosmos.Table](https://nuget.org/packages/MessageTransit.Azure.Cosmos.Table/)
* [MessageTransit.DapperIntegration](https://nuget.org/packages/MessageTransit.DapperIntegration/)
* [MessageTransit.DynamoDb](https://nuget.org/packages/MessageTransit.DynamoDb/)
* [MessageTransit.EntityFrameworkCore](https://nuget.org/packages/MessageTransit.EntityFrameworkCore/)
* [MessageTransit.Marten](https://nuget.org/packages/MessageTransit.Marten/)
* [MessageTransit.MongoDb](https://nuget.org/packages/MessageTransit.MongoDb/)
* [MessageTransit.NHibernate](https://nuget.org/packages/MessageTransit.NHibernate/)
* [MessageTransit.Redis](https://nuget.org/packages/MessageTransit.Redis/)

### Message Data

* [MessageTransit.AmazonS3](https://nuget.org/packages/MessageTransit.AmazonS3/)
* MessageTransit.Azure.Storage (not yet published)

### Scheduling

* [MessageTransit.Hangfire](https://nuget.org/packages/MessageTransit.Hangfire/)
* [MessageTransit.Quartz](https://nuget.org/packages/MessageTransit.Quartz/)

### Interoperability and Serialization

* [MessageTransit.Interop.NServiceBus](https://nuget.org/packages/MessageTransit.Interop.NServiceBus/)
* [MessageTransit.Newtonsoft](https://nuget.org/packages/MessageTransit.Newtonsoft/)
* [MessageTransit.MessagePack](https://nuget.org/packages/MessageTransit.MessagePack/)

### Other

* [MessageTransit.Analyzers](https://nuget.org/packages/MessageTransit.Analyzers/)
* [MessageTransit.SignalR](https://nuget.org/packages/MessageTransit.SignalR/)
* [MessageTransit.StateMachineVisualizer](https://nuget.org/packages/MessageTransit.StateMachineVisualizer/)
* [MessageTransit.TestFramework](https://nuget.org/packages/MessageTransit.TestFramework/)
