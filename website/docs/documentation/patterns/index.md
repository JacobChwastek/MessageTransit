# Patterns

MessageTransit implements several message patterns, making it easy for developers to apply those patterns to their applications.

- [Sagas](saga/index.md): coordinate long-running processes with consumer sagas and saga state machines
- [Monitor a routing slip with a saga](routing-slips/monitor-via-saga.md): track the progress of a routing slip using a saga state machine
- [Claim Check](claim-check.md): store large message content outside the message broker using message data
- [Durable Futures](durable-futures.md): track a command and its eventual result with a durable, saga-based future
- [In-Memory Outbox](in-memory-outbox.md): buffer messages published or sent by a consumer until the consumer completes successfully
- [Transactional Outbox](transactional-outbox.md): store messages in the application database in the same transaction as the business data
- [NewId](newid.md): generate sequential unique identifiers
- [Job Consumers](job-consumers.md): run long-running jobs without holding a broker message lock
