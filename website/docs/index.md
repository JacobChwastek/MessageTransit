---
title: MessageTransit
---

# MessageTransit

MessageTransit is an open-source distributed application framework for .NET. It gives applications one programming model for messaging over RabbitMQ, Azure Service Bus, Amazon SQS, ActiveMQ and SQL databases, with sagas, routing slips, retries and a transactional outbox built in.

MessageTransit targets .NET 10. [About MessageTransit](about.md) describes where it comes from and how it is licensed.

[Get started](introduction/index.md) · [Quick starts](quick-starts/index.md)

```bash
dotnet add package MessageTransit
```

## What it gives you

<div class="grid cards" markdown>

-   **Durable Messaging**

    ---

    - Reliable message delivery with retries, redelivery, and outbox patterns.
    - Dead letter queues and error handling built in.
    - Transactional messaging ensures data consistency.

-   **Loosely Coupled Services**

    ---

    - Publish/subscribe patterns that decouple producers from consumers.
    - Message contracts define boundaries, not implementations.
    - Evolve your system without breaking existing consumers.

-   **Workflow Orchestration**

    ---

    - **Saga state machines** manage complex multi-step workflows.
    - **Routing slips** orchestrate distributed business processes.
    - Build resilient, long-running processes with built-in persistence.

</div>
