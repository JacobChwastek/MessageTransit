# In Memory

The in-memory transport is a great tool for testing, as it doesn't require a message broker to be installed or running. It's also very fast. It is not durable: messages are lost when the bus stops or the process ends, so it is not suitable for production workloads that need durability.

> [!WARNING]
> The in-memory transport is intended for use within a single process only. It cannot be used to communicate between multiple processes (even if they are on the same machine).

## Broker Topology

The in-memory transport uses an in-memory message fabric that replicates the behavior of RabbitMQ, including exchanges (fan-out, direct, and topic) and queues.
