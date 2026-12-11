# SQL/DB

The SQL database transport is implemented for both PostgreSQL and SQL Server.

## Transport Functions

MessageTransit uses PostgreSQL functions or SQL Server stored procedures for all transport operations. These functions are built to manage the constraints of the
transport, such as message locking, redelivery, and subscription.

For completeness, the functions are detailed below, using the PostgreSQL names and signatures. The SQL Server stored procedures have equivalent PascalCase names, such as `CreateQueueV2` and `SendMessageV2`.

### Create Queue

```sql
create_queue_v2(queue_name text,
                auto_delete integer DEFAULT NULL,
                max_delivery_count integer DEFAULT NULL)
```

Creates a queue with its associated *error* and *dead-letter* queues. The resulting three queues each have their own *type*. If *max_delivery_count* is not specified, the queues use a maximum delivery count of 10.

`create_queue(queue_name text, auto_delete integer DEFAULT NULL)` is a compatibility wrapper that calls `create_queue_v2` without a maximum delivery count.

### Create Topic

```sql
create_topic(topic_name text)
```

Creates a topic.

### Create Topic Subscription

```sql
create_topic_subscription(source_topic_name text, 
                          destination_topic_name text, 
                          type integer,
                          routing_key text DEFAULT '',
                          filter jsonb DEFAULT '{}')
```

Creates a subscription from one topic to another topic.

### Create Queue Subscription

```sql
create_queue_subscription(source_topic_name text, 
                          destination_queue_name text, 
                          type integer,
                          routing_key text DEFAULT '',
                          filter jsonb DEFAULT '{}')
```

Creates a subscription from a topic to a queue.

### Purge Queue

```sql
purge_queue(queue_name text)
```

Removes all messages from a queue, including messages in the *error* and *dead-letter* sub-queues.

### Fetch Messages

```sql
fetch_messages(queue_name text,
               fetch_consumer_id uuid,
               fetch_lock_id uuid,
               lock_duration interval,
               fetch_count integer DEFAULT 1)
```

Fetches messages from the specified queue.

### Fetch Messages Partitioned

```sql
fetch_messages_partitioned(queue_name text,
               fetch_consumer_id uuid,
               fetch_lock_id uuid,
               lock_duration interval,
               fetch_count integer DEFAULT 1,
               concurrent_count integer DEFAULT 1,
               ordered integer DEFAULT 0)
```

Fetches messages from the specified queue using the partitioned receive mode.

### Delete Message

```sql
delete_message(message_delivery_id bigint, 
               lock_id uuid)
```

Deletes a message that was previously fetched with the specified *lock_id*.

### Renew Message Lock

```sql
renew_message_lock(message_delivery_id bigint, 
                   lock_id uuid, 
                   duration interval)
```

Renews (extends) the lock on a message that was previously fetched with the specified *lock_id*.

### Move Message

```sql
move_message(message_delivery_id bigint, 
             lock_id uuid, 
             queue_name text, 
             queue_type integer, 
             headers jsonb)
```

Moves a message that was previously fetched with the specified *lock_id* to the destination queue, adding the headers to the message delivery. Typically used
by the receive endpoint to either dead-letter (skipped) or fault (error) a message.

### Unlock Message

```sql
unlock_message(message_delivery_id bigint, 
               lock_id uuid,
               delay interval,
               headers jsonb)
```

Unlocks a message that was previously fetched with the specified *lock_id*, adding the specified delay to the *enqueue_time* and any additional headers.
Typically used when delayed message redelivery is used, or when faults are thrown back to the transport.

### Send Message

```sql
send_message_v2(entity_name text,
                priority integer DEFAULT NULL,
                transport_message_id uuid DEFAULT gen_random_uuid(),
                body jsonb DEFAULT NULL,
                binary_body bytea DEFAULT NULL,
                content_type text DEFAULT NULL,
                message_type text DEFAULT NULL,
                message_id uuid DEFAULT NULL,
                correlation_id uuid DEFAULT NULL,
                conversation_id uuid DEFAULT NULL,
                request_id uuid DEFAULT NULL,
                initiator_id uuid DEFAULT NULL,
                source_address text DEFAULT NULL,
                destination_address text DEFAULT NULL,
                response_address text DEFAULT NULL,
                fault_address text DEFAULT NULL,
                sent_time timestamptz DEFAULT NULL,
                expiration_time timestamptz DEFAULT NULL,
                headers jsonb DEFAULT NULL,
                host jsonb DEFAULT NULL,
                partition_key text DEFAULT NULL,
                routing_key text DEFAULT NULL,
                delay interval DEFAULT INTERVAL '0 seconds',
                scheduling_token_id uuid DEFAULT NULL)
```

Sends a message to the *entity_name* queue with all the specified properties. The message delivery uses the maximum delivery count of the queue.

`send_message`, which takes a *max_delivery_count* argument instead of *expiration_time*, is a compatibility wrapper that calls `send_message_v2`. Its *max_delivery_count* argument is ignored.

### Publish Message

```sql
publish_message_v2(entity_name text,
                   priority integer DEFAULT NULL,
                   transport_message_id uuid DEFAULT gen_random_uuid(),
                   body jsonb DEFAULT NULL,
                   binary_body bytea DEFAULT NULL,
                   content_type text DEFAULT NULL,
                   message_type text DEFAULT NULL,
                   message_id uuid DEFAULT NULL,
                   correlation_id uuid DEFAULT NULL,
                   conversation_id uuid DEFAULT NULL,
                   request_id uuid DEFAULT NULL,
                   initiator_id uuid DEFAULT NULL,
                   source_address text DEFAULT NULL,
                   destination_address text DEFAULT NULL,
                   response_address text DEFAULT NULL,
                   fault_address text DEFAULT NULL,
                   sent_time timestamptz DEFAULT NULL,
                   expiration_time timestamptz DEFAULT NULL,
                   headers jsonb DEFAULT NULL,
                   host jsonb DEFAULT NULL,
                   partition_key text DEFAULT NULL,
                   routing_key text DEFAULT NULL,
                   delay interval DEFAULT INTERVAL '0 seconds',
                   scheduling_token_id uuid DEFAULT NULL)
```

Publishes a message to the *entity_name* topic with all the specified properties. Queues with matching subscriptions to the topic will each receive an instance
of the message, using the maximum delivery count of each queue.

`publish_message`, which takes a *max_delivery_count* argument instead of *expiration_time*, is a compatibility wrapper that calls `publish_message_v2`. Its *max_delivery_count* argument is ignored.

### Delete Scheduled Message

```sql
delete_scheduled_message(token_id uuid)
```

Deletes a previously scheduled message using the *token_id*.

### Touch Queue

```sql
touch_queue(queue_name text)
```

When a receive endpoint doesn't receive any messages from a queue for a period of time, and that queue is an auto-delete queue, this function is called to
add metrics for the queue so that it isn't automatically deleted.

### Process Metrics

```sql
process_metrics(row_limit int DEFAULT 10000)
```

A background function used to process queue metrics, which includes messages consumed, faulted, and dead-lettered. Called periodically by the transport's
background maintenance. Metrics can be viewed using the `queues` view.

### Purge Topology

```sql
purge_topology()
```

A background function used to purge any auto-delete queues that have reached their idle threshold. Called periodically by the transport's background maintenance.

### Dead-Letter Messages

```sql
dead_letter_messages(queue_name text,
                     message_count int)
```

Moves up to *message_count* messages whose delivery count has reached their maximum delivery count from the queue to its *dead-letter* queue. Called by
receive endpoints when no messages are available.

### Remove Orphaned Messages

```sql
remove_orphaned_messages(row_limit int DEFAULT 10000)
```

A background function that deletes up to *row_limit* messages that no longer have a message delivery in any queue. Called periodically by the transport's
background maintenance.

## End-User Functions

### Requeue Messages

```sql
requeue_messages(queue_name text, 
                 source_queue_type int, 
                 target_queue_type int, 
                 message_count int,
                 delay interval DEFAULT INTERVAL '0 seconds', 
                 redelivery_count int DEFAULT 10)
```

Use this function to move messages from the *error* or *dead-letter* queue back to the main queue. Up to *message_count* messages are moved. An optional
_delay_ can be added to the current time to delay the message redelivery. An additional *redelivery_count* can also be added to the message's 
*max_delivery_count* to ensure the message can be consumed if the delivery count previously exceeded the delivery count limit.

### Requeue Message

```sql
requeue_message(message_delivery_id bigint,
                target_queue_type int,
                delay interval DEFAULT INTERVAL '0 seconds',
                redelivery_count int DEFAULT 10)
```

Use this function to move a message from the *error* or *dead-letter* queue back to the main queue. An optional
_delay_ can be added to the current time to delay the message redelivery. An additional *redelivery_count* can also be added to the message's 
*max_delivery_count* to ensure the message can be consumed if the delivery count previously exceeded the delivery count limit.

## Views

### Queues

```sql
SELECT * FROM queues;
```

Returns one row per queue with its current message counts and recent metrics. The columns include *queue_name*, *queue_auto_delete*, *ready*,
*scheduled*, *errored*, *dead_lettered*, *locked*, *consume_count*, *error_count*, *dead_letter_count*, *count_duration*, and
*queue_max_delivery_count*.

### Subscriptions

```sql
SELECT * FROM subscriptions;
```

Returns one row per subscription, with the source *topic_name*, the *destination_type* (`topic` or `queue`), the *destination_name*, the
*subscription_type*, and the *routing_key*.

## Tables

The tables used by the SQL transport include:

| Table                | Contents                                                                                                    |
|----------------------|-------------------------------------------------------------------------------------------------------------|
| `queue`              | One row for each queue and each of its *error* and *dead-letter* queues, with the queue type, auto-delete setting, and maximum delivery count |
| `topic`              | One row for each topic                                                                                      |
| `topic_subscription` | Subscriptions from a source topic to a destination topic, with the subscription type, routing key, and filter |
| `queue_subscription` | Subscriptions from a source topic to a destination queue, with the subscription type, routing key, and filter |
| `message`            | The message body and properties, such as the message type, identifiers, addresses, and headers, stored once per message |
| `message_delivery`   | One row for each delivery of a message to a queue, with the priority, enqueue time, lock, and delivery counts |
| `queue_metric`       | Consume, error, and dead-letter counts for each queue, aggregated by `process_metrics`                     |

### Queue Type

| Type | Description       |
|------|-------------------|
| 1    | Queue             |
| 2    | Error queue       |
| 3    | Dead-letter queue |

### Subscription Type

| Type | Description                |
|------|----------------------------|
| 1    | All                        |
| 2    | Routing Key                |
| 3    | Pattern (uses Routing Key) |
