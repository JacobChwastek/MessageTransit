# Azure Functions

> [!WARNING]
> `MessageTransit.WebJobs.ServiceBus` and `MessageTransit.WebJobs.EventHubs` integrate with the Azure Functions in-process model, which uses the WebJobs SDK and `FunctionsStartup`. Microsoft ended support for the in-process model on November 10, 2026, and that model runs only on .NET 8, while these packages target .NET 10, so an in-process function host cannot load them. MessageTransit does not provide an integration for the isolated worker model. For scale-to-zero hosting, use Azure Container Apps instead.
>
> These packages are not yet published on NuGet.org. To use them, [build the packages from source](https://github.com/JacobChwastek/MessageTransit#build-source-and-local-packages).

Azure Functions is a consumption-based compute solution that only runs code when there is work to be done. The MessageTransit WebJobs packages connect Azure Service Bus and Azure Event Hubs triggers in the in-process model to MessageTransit consumers, sagas, and activities.

> [!NOTE]
> Many of MessageTransit's capabilities are either limited or unavailable due to the underlying Azure Functions runtime.
> Azure has significantly better offerings for consumption-based, scale-to-zero service hosting. For instance, Azure Container Apps allows a complete Docker container
> deployment model with full scale-to-zero support for both HTTP and Azure Service Bus queues and enables the complete MessageTransit feature set.

## Azure Function Configuration

The functions [host.json](https://learn.microsoft.com/en-us/azure/azure-functions/functions-bindings-service-bus#hostjson-settings) file should set _autoCompleteMessages_ to true. MessageTransit also sets `ServiceBusOptions.AutoCompleteMessages` to true when it configures the bus. This is so that the message is acknowledged by the Azure Functions runtime, which removes it from the queue once processing has completed successfully.

```json
{
  "version": "2.0",
  "logging": {
    "applicationInsights": {
      "samplingSettings": {
        "isEnabled": true
      }
    },
    "logLevel": {
      "MessageTransit": "Debug",
      "OrderService.Functions": "Information"
    }
  },
  "extensions": {
    "serviceBus": {
      "prefetchCount": 32,
      "autoCompleteMessages": true,
      "maxConcurrentCalls": 32,
      "maxAutoLockRenewalDuration": "00:30:00"
    },
    "eventHubs": {
      "maxEventBatchSize": 64,
      "prefetchCount": 256,
      "batchCheckpointFrequency": 1
    }
  }
}
```

The settings for _prefetchCount_, _maxConcurrentCalls_, and _maxAutoLockRenewalDuration_ are the most important – these will directly affect the performance of an Azure Function.

The function should include a Startup class, which is called on startup by the Azure Functions framework. The example below configures MessageTransit, registers the consumers for use, and adds a scoped type for an Azure function class.

```csharp
using MessageTransit;
using Microsoft.Azure.Functions.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

[assembly: FunctionsStartup(typeof(OrderService.Functions.Startup))]

namespace OrderService.Functions
{
    public class Startup :
        FunctionsStartup
    {
        public override void Configure(IFunctionsHostBuilder builder)
        {
            builder.Services
                .AddScoped<SubmitOrderFunctions>() // add your functions as scoped
                .AddMessageTransitForAzureFunctions(cfg =>
                {
                    cfg.AddConsumersFromNamespaceContaining<ConsumerNamespace>();
                });
        }
    }
}

```

> [!NOTE]
> Azure Functions using Azure Service Bus or Azure Event Hubs require the queue, subscription, topic, or event hub to exist prior to starting the function service. If the messaging entity does not exist, the function will not be bound, and messages or events will not be delivered. Service Bus messages sent or published by MessageTransit running inside an Azure Function will, however, create the appropriate topics and/or queues as needed.

### Azure Service Bus

The bindings for using MessageTransit with Azure Service Bus are shown below.

```csharp
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using MessageTransit;
using Microsoft.Azure.WebJobs;

public class SubmitOrderFunctions
{
    const string SubmitOrderQueueName = "input-queue";
    readonly IMessageReceiver _receiver;

    public SubmitOrderFunctions(IMessageReceiver receiver)
    {
        _receiver = receiver;
    }

    [FunctionName("SubmitOrder")]
    public Task SubmitOrderAsync([ServiceBusTrigger(SubmitOrderQueueName)]
        ServiceBusReceivedMessage message, CancellationToken cancellationToken)
    {
        return _receiver.HandleConsumer<SubmitOrderConsumer>(SubmitOrderQueueName, message, cancellationToken);
    }
}
```

In the example above, the _HandleConsumer_ method is used to configure a specific consumer on the message receiver.

> Message receivers are cached by _entityName_. Once a message receiver has been used, the configuration cannot be changed. 

To configure the consumer pipeline, such as to add `UseMessageRetry` middleware, use a `ConsumerDefinition` for the consumer type.

### Event Hub

The bindings for using MessageTransit with Azure Event Hub are shown below. In addition to the event hub name, the _Connection_ must also be specified. The `IEventReceiver` is registered by calling `AddMessageTransitEventHub()` on the service collection, in addition to `AddMessageTransitForAzureFunctions`.

```csharp
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.EventHubs;
using MessageTransit;
using Microsoft.Azure.WebJobs;

public class AuditOrderFunctions
{
    const string AuditOrderEventHubName = "input-hub";
    readonly IEventReceiver _receiver;

    public AuditOrderFunctions(IEventReceiver receiver)
    {
        _receiver = receiver;
    }

    [FunctionName("AuditOrder")]
    public Task AuditOrderAsync([EventHubTrigger(AuditOrderEventHubName, Connection = "AzureWebJobsEventHub")]
        EventData message, CancellationToken cancellationToken)
    {
        return _receiver.HandleConsumer<AuditOrderConsumer>(AuditOrderEventHubName, message, cancellationToken);
    }
}
```

> [!WARNING]
> Messages sent or published from the function are delivered through Azure Service Bus; producing to other event hubs is not supported.

### Testing Locally

To test locally, a settings files must be created. Connections strings for the various services, along with the Application Insights connection string, can be configured.

```json
{
  "IsEncrypted": false,
  "Values": {
    "FUNCTIONS_WORKER_RUNTIME": "dotnet",
    "AzureWebJobsStorage": "",
    "AzureWebJobsServiceBus": "",
    "AzureWebJobsEventHub": "",
    "FUNCTIONS_EXTENSION_VERSION": "~4",
    "APPINSIGHTS_INSTRUMENTATIONKEY": "",
    "APPLICATIONINSIGHTS_CONNECTION_STRING": "InstrumentationKey="
  }
}
```
