# Kafka Rider

Apache Kafka is a distributed streaming platform for building real-time data pipelines and streaming applications.

Kafka is designed to handle high volume, high throughput, and low-latency data streaming. It can handle millions of events per second and can handle terabytes of data without data loss. It stores streams of records in a fault-tolerant way and allows real-time data processing.

Kafka uses a publish-subscribe model where producers write data to topics and consumers read data from topics. Topics are split into partitions and each partition is replicated across multiple brokers for fault tolerance.

Kafka also supports features such as data compression, partitioning, and replication.

Kafka is often used in big data and real-time data pipeline architectures, for stream processing, log aggregation, real-time analytics, and event sourcing. It can be integrated with many programming languages and frameworks, including Java, .NET, C++, Ruby, and Python.

MessageTransit supports Kafka as a [rider](../concepts/riders.md), in the `MessageTransit.Kafka` package. See [Kafka Configuration](../configuration/transports/kafka.md) to configure it.
