# Roslyn Analyzer

MessageTransit has a code analyzer which detects potential issues and provides code fixes for some of them.

NuGet package: [MessageTransit.Analyzers](https://nuget.org/packages/MessageTransit.Analyzers/)

## Rules

| Rule ID | Category    | Severity | Description                                                                                                                                  | Code fix                                          |
|:--------|:------------|:---------|:---------------------------------------------------------------------------------------------------------------------------------------------|:--------------------------------------------------|
| MTA0001 | Usage       | Warning  | A MessageTransit method that returns a `Task`, such as `Send`, `Publish`, or `RespondAsync`, is not awaited or captured and may result in message loss. | None                                              |
| MCA0001 | Usage       | Error    | An anonymous type passed to a message initializer does not map to the message contract, because one or more of its properties are incompatible. | None                                              |
| MCA0002 | Usage       | Error    | The message contract used with a message initializer does not have a valid structure.                                                        | None                                              |
| MCA0003 | Usage       | Info     | An anonymous type passed to a message initializer is missing properties that are in the message contract.                                    | Add missing properties                            |
| MCA2016 | Reliability | Info     | A method with an overload that accepts a `CancellationToken` is called without one, while the `CancellationToken` of a `ConsumeContext` is available. | Forward the cancellation token to the method call |

## Message Initializers

[Message Initializers](../../concepts/producers.md#message-initialization) are used to initialize a message without having to create a backing class. Rules MCA0001, MCA0002, and MCA0003 check the anonymous types passed to message initializers against the message contract.

The analyzer supports methods that accept an `object` _values_ argument, including:

- `ISendEndpoint.Send<T>(object values)`
- `IPublishEndpoint.Publish<T>(object values)`
- `ConsumeContext.RespondAsync<T>(object values)`

## ConsumeContext CancellationToken

Rule MCA2016 is similar to [CA2016](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca2016), but it is able to recognize when a `CancellationToken` is available from `ConsumeContext` or any of its implementations.
