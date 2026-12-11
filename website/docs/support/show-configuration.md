# Show Configuration

A bus instance is composed of many classes, all of which are wired together to form a connection pipeline of
message processing goodness. This brings a bit of complexity, as there are many moving parts behind the curtain.
To help troubleshoot and understand how a bus is configured, it is possible to probe the bus and return an object
graph of the bus.

To probe bus configuration, use the `GetProbeResult` method as shown below. The result can be serialized to JSON using the message serializer options. In a console application, `BuildServiceProvider` comes from the `Microsoft.Extensions.DependencyInjection` package.

```csharp
using System.Text.Json;
using MessageTransit;
using MessageTransit.Introspection;
using MessageTransit.Serialization;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();

services.AddMessageTransit(x =>
{
    x.AddConsumer<UpdateCustomerAddressConsumer>();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.Host("rabbitmq://localhost/test");

        cfg.ReceiveEndpoint("input_queue", e =>
        {
            e.ConfigureConsumer<UpdateCustomerAddressConsumer>(context);
        });
    });
});

await using var provider = services.BuildServiceProvider();

var busControl = provider.GetRequiredService<IBusControl>();

ProbeResult result = busControl.GetProbeResult();

Console.WriteLine(JsonSerializer.Serialize(result, SystemTextJsonMessageSerializer.Options));
```

The resulting output for the configuration above would be similar to the following (indented for readability). The bus has not been started, so the host shows no connection.

```json
{
  "resultId": "7b7c91fe-37e3-4cf8-adda-5fa0090af1a0",
  "probeId": "b2c10000-0000-0000-6042-08df50b785ce",
  "startTimestamp": "2026-12-02T21:02:06.4036Z",
  "duration": "00:00:00.0120320",
  "host": {
    "machineName": "MY-HOST",
    "processName": "TestService",
    "processId": 4242,
    "assembly": "TestService",
    "assemblyVersion": "1.0.0.0",
    "frameworkVersion": "10.0.11",
    "messageTransitVersion": "1.0.0.0",
    "operatingSystemVersion": "Unix 6.8.0.0"
  },
  "results": {
    "bus": {
      "address": "rabbitmq://localhost/test/MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf?temporary=true",
      "host": {
        "type": "RabbitMQ",
        "host": "localhost",
        "port": 5672,
        "virtualHost": "test",
        "heartbeat": "00:00:00",
        "ssl": false,
        "source": {
          "type": "MessageTransit.Agents.PipeContextSupervisor<MessageTransit.RabbitMqTransport.ConnectionContext>",
          "hasContext": false
        },
        "receiveEndpoint": [
          {
            "name": "input_queue",
            "receiveTransport": {
              "type": "RabbitMQ",
              "exchangeName": "input_queue",
              "exchangeArguments": {},
              "exchangeType": "fanout",
              "durable": true,
              "autoDelete": false,
              "exclusive": false,
              "queueName": "input_queue",
              "queueArguments": {},
              "bindingArguments": {},
              "prefetchCount": 28,
              "purgeOnStartup": false,
              "exclusiveConsumer": false,
              "noAck": false,
              "bindQueue": true,
              "consumeArguments": {},
              "topology": {
                "exchange": [
                  {
                    "name": "input_queue",
                    "type": "fanout",
                    "durable": true,
                    "autoDelete": false
                  },
                  {
                    "name": "TestService.Contracts:UpdateCustomerAddress",
                    "type": "fanout",
                    "durable": true,
                    "autoDelete": false
                  }
                ],
                "queue": {
                  "name": "input_queue",
                  "durable": true,
                  "autoDelete": false,
                  "exclusive": false
                },
                "exchange-binding": {
                  "source": "TestService.Contracts:UpdateCustomerAddress",
                  "destination": "input_queue"
                },
                "queue-binding": {
                  "source": "input_queue",
                  "destination": "input_queue"
                }
              }
            },
            "filters": [
              {
                "filterType": "deadLetter",
                "filters": {
                  "filterType": "dead-letter"
                }
              },
              {
                "filterType": "rescue",
                "filters": [
                  {
                    "filterType": "generateFault"
                  },
                  {
                    "filterType": "moveFault"
                  }
                ]
              },
              {
                "filterType": "deserialize",
                "serializers": {
                  "json": {
                    "contentType": "application/vnd.messagetransit+json",
                    "provider": "System.Text.Json"
                  }
                },
                "consumePipe": {
                  "filters": {
                    "filterType": "dispatchPipe",
                    "outputType": "MessageTransit.ConsumeContext<TestService.Contracts.UpdateCustomerAddress>",
                    "consumer": {
                      "type": "TestService.Contracts.UpdateCustomerAddressConsumer",
                      "consumerFactory": {
                        "source": "scope",
                        "consumerType": "TestService.Contracts.UpdateCustomerAddressConsumer",
                        "provider": "dependencyInjection"
                      },
                      "consume": {
                        "method": "Consume(ConsumeContext<TestService.Contracts.UpdateCustomerAddress> context)"
                      }
                    }
                  }
                }
              }
            ]
          },
          {
            "name": "MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf",
            "receiveTransport": {
              "type": "RabbitMQ",
              "exchangeName": "MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf",
              "exchangeArguments": {},
              "exchangeType": "fanout",
              "durable": false,
              "autoDelete": true,
              "exclusive": false,
              "queueExpiration": "00:01:00",
              "queueName": "MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf",
              "queueArguments": {
                "x-expires": 60000
              },
              "bindingArguments": {},
              "prefetchCount": 28,
              "purgeOnStartup": false,
              "exclusiveConsumer": false,
              "noAck": false,
              "bindQueue": true,
              "consumeArguments": {},
              "topology": {
                "exchange": {
                  "name": "MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf",
                  "type": "fanout",
                  "durable": false,
                  "autoDelete": true
                },
                "queue": {
                  "name": "MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf",
                  "durable": false,
                  "autoDelete": false,
                  "exclusive": true,
                  "argument": {
                    "key": "x-expires",
                    "value": 60000
                  }
                },
                "queue-binding": {
                  "source": "MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf",
                  "destination": "MyHost_TestService_bus_smyoyyyyyyyyy9uqbdxibphfgf"
                }
              }
            },
            "filters": [
              {
                "filterType": "deadLetter",
                "filters": {
                  "filterType": "discard-dead-letter"
                }
              },
              {
                "filterType": "rescue",
                "filters": [
                  {
                    "filterType": "generateFault"
                  },
                  {
                    "filterType": "discardFault"
                  }
                ]
              },
              {
                "filterType": "deserialize",
                "serializers": {
                  "json": {
                    "contentType": "application/vnd.messagetransit+json",
                    "provider": "System.Text.Json"
                  }
                },
                "consumePipe": {}
              }
            ]
          }
        ]
      }
    }
  }
}
```
