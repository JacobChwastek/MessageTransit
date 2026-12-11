# ActiveMQ Transport

ActiveMQ is an open-source message broker that implements the Java Message Service (JMS) API, as well as other protocols such as Advanced Message Queuing Protocol (AMQP), Streaming Text Oriented Messaging Protocol (STOMP), and MQ Telemetry Transport (MQTT).

ActiveMQ can be used to decouple and distribute systems by sending messages between them. It supports a variety of messaging patterns, including point-to-point, publish/subscribe, and request/response. It also provides features such as message persistence, load balancing, and clustering, which allow for high availability and scalability.

ActiveMQ also has a built-in management console, which allows for monitoring and management of the broker, queues, and connections. It also supports various plugins, such as the Apache Camel plugin, that provide additional functionality.

## ActiveMQ Artemis

ActiveMQ Artemis is the next-generation broker of the ActiveMQ project, based on the HornetQ code base. It is designed to handle large numbers of concurrent clients and large volumes of messages, while providing low latency and high throughput.

See [ActiveMQ Configuration](../configuration/transports/activemq.md) to configure ActiveMQ Classic or Artemis with MessageTransit.
