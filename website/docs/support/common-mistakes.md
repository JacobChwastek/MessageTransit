# Common Mistakes

Over the years, there are certain concepts that can be confusing and lead to questions for developers new to MessageTransit (or message-based asynchronous programming). A few of the common mistakes, issues, and gotchas are described below.

> [!NOTE]
> Have you started the bus? If messages are not consumed, requests time out, or anything else behaves unexpectedly, check that the bus is running. When you call `AddMessageTransit` in an application that uses the .NET generic host, the bus starts and stops with the host. If you create a bus with `Bus.Factory`, or remove the hosted service, call `StartAsync` on `IBusControl` before sending, publishing or using the request client, and `StopAsync` on shutdown.

### Sharing a queue

Each receive endpoint needs to have a unique queue name! If multiple receive endpoints are created,
each should have a different queue name so that messages are not skipped.

If two receive endpoints share the same queue name, yet have different consumers subscribed, messages
which are received by one endpoint but meant for the other will be moved to the _skipped_ queue. It
would be like sharing a mailbox with your neighbor, sometimes you get all the mail, sometimes they
get all the mail.

### Send/Publish Only

A bus that only sends or publishes messages must still be started. Failure to start the bus can lead to some strange side effects. Every bus, even one without receive endpoints, must be started and eventually stopped. With `AddMessageTransit` and the .NET generic host, the hosted service does this; a bus created with `Bus.Factory` must be started and stopped by the application.

### How do I load balance consumers across machines?

To load balance consumers, the process with the receive endpoint can be hosted on multiple servers.
As long as each receive endpoint has the same consumers registered, the messages will be received
by the first available consumer across all of the machines.

#### What links two bus instances together?

This is a common question. The message contract links them: subscribe to message A to receive message A. MessageTransit wires it all together.

### Should I use message priorities?

RabbitMQ (`EnablePriority` on the queue and `SetPriority` on the send context), ActiveMQ (`SetPriority`) and the SQL transport (`SetPriority`) support message priority. Often a better option is a separate queue for urgent messages.

Message priorities are used to allow a message to jump to the front
of the line. When people ask for this feature they usually have multiple
types of messages all being delivered to the same queue. The problem
is that each message has a different SLA (usually the one with the
shorter time window is the one getting the priority flag). The problem
is that without priorities the important message gets stuck behind the
less important/urgent ones.

A separate queue avoids the problem: stop sharing a single queue, and instead establish a second queue. By adding another queue as a separate receive endpoint, you now have two queues, one for the important things and one for the less urgent things. This helps with monitoring queue depths, error rates, etc.

#### Request client throws a timeout exception

MessageTransit uses a temporary non-durable queue and has a consumer to handle responses. This temporary queue only get configured and created when you _start the bus_. If you forget to start the bus in your application code, the request client will fail with a timeout, waiting for a response.

#### Reading

https://lostechies.com/jimmybogard/2010/11/18/queues-are-still-queues/

### I want to know if another bus is subscribed to my message.

> So, if you try to program this way, you're going to have a bad time. ;)

Knowing that you have a subscriber is not the concern of your application.
It is something the system architect should know, but not the application.
Most likely, the states of the protocol need to be modeled
more explicitly, by using a saga.
