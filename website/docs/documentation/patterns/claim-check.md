# Claim Check

> Implemented as Message Data

Message brokers are built to be fast, and when it comes to messages, _size matters_. In this case, however, bigger is not better — large messages negatively impact broker performance.

MessageTransit offers a built-in solution which stores large data (either a string or a byte array) in a separate repository and replaces it with a reference to the stored data (a URI) in the message body. When the message is consumed, the reference is replaced with the original data which is loaded from the repository.

Message data is an implementation of the [Claim Check](https://www.enterpriseintegrationpatterns.com/patterns/messaging/StoreInLibrary.html) pattern.

> [!TIP]
> The message producer and consumer must both have access to the message data repository.

## Usage

To use message data, add a `MessageData<T>` property to a message. Properties can be anywhere in the message, nested within message properties, or in collections such as arrays, lists, or dictionaries. The generic argument `T` can be `string`, `byte[]`, `Stream`, or a class, record, or interface message type, which is stored as serialized JSON.

```csharp
public interface IndexDocumentContent
{
    Guid DocumentId { get; }
    MessageData<byte[]> Document { get; }
}
```

The bus must be configured to use message data, specifying the message data repository.

```csharp
IMessageDataRepository messageDataRepository = new InMemoryMessageDataRepository();

services.AddMessageTransit(x =>
{
    x.AddConsumer<IndexDocumentConsumer>();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.UseMessageData(messageDataRepository);

        cfg.ConfigureEndpoints(context);
    });
});
```

The message data configuration applies to every receive endpoint on the bus.

Configuring the message data middleware (via `UseMessageData`) adds a transform to replace any deserialized message data reference with an object that loads the message data asynchronously. By using middleware, the consumer doesn't need to use the message data repository. The consumer can simply use the property value to access the message data (asynchronously, of course). If the message data was not loaded, an exception will be thrown. The `HasValue` property is `true` if message data is present.

```csharp
public class IndexDocumentConsumer :
    IConsumer<IndexDocumentContent>
{
    public async Task Consume(ConsumeContext<IndexDocumentContent> context)
    {
        byte[] document = await context.Message.Document.Value;
    }
}
```

To initialize a message contract with one or more `MessageData<T>` properties, the `byte[]`, `string`, or `Stream` value can be specified and the data will be stored to the repository by the initializer. If the message has the _TimeToLive_ header property specified, that same value will be used for the message data in the repository.

```csharp
Guid documentId = NewId.NextGuid();
byte[] document = new byte[100000]; // get byte array, or a big string

await endpoint.Send<IndexDocumentContent>(new
{
    DocumentId = documentId,
    Document = document
});
```

If using a message class, or not using a message initializer, the data must be stored to the repository explicitly.

```csharp
class IndexDocumentContentMessage :
    IndexDocumentContent
{
    public Guid DocumentId { get; set; }
    public MessageData<byte[]> Document { get; set; }
}

Guid documentId = NewId.NextGuid();
byte[] document = new byte[100000]; // get byte array, or a big string

await endpoint.Send<IndexDocumentContent>(new IndexDocumentContentMessage
{
    DocumentId = documentId,
    Document = await repository.PutBytes(document, TimeSpan.FromDays(1))
});
```

The message data is stored, and the reference added to the outbound message.

> [!NOTE]
> In the event of message retries in consumer memory a reference to the stream is held.
> On the first attempt the message stream is read then you may need to rewind the stream to make it available to read from again on retries
>
> ```csharp
>  if (msg.Payload.HasValue)
> {
>     Stream s = await msg.Payload.Value;
>
>     using (StreamReader sr = new StreamReader(s, leaveOpen: true))
>     {
>         messageBody = await sr.ReadToEndAsync();
>
>         // In the case of retries, the Stream has likely already been read on previous attempts.
>         // The consumer doesn't put a message back on the queue if it is being retried and is held in memory by the consumer for retries
>         // so you will need to 'rewind' the stream to the beginning so it is ready to be read again on subsequent attempts
>         s.Seek(0, SeekOrigin.Begin);
>     }
> }
> ```
>
> Note that in this example the StreamReader argument `leaveOpen` is set to true to avoid disposing of the stream.
> This means that you may need to manually dispose of the stream to avoid memory leaks when the message has been successful or faulted

## Configuration

There are several configuration settings available to adjust message data behavior.

### Time To Live

By default, message data has no time-to-live. To specify a default time-to-live, set the default as shown.

```csharp
MessageDataDefaults.TimeToLive = TimeSpan.FromDays(2);
```

This setting specifies the default value when calling the repository, it is up to the repository to apply any time-to-live values to the actual message data.

If the `SendContext` has specified a time-to-live value, that value is applied to the message data automatically (when using message initializers). To add extra time, perhaps to account for system latency or differences in time, extra time can be added.

```csharp
MessageDataDefaults.ExtraTimeToLive = TimeSpan.FromMinutes(5);
```

### Inline Threshold

A threshold can be specified so that smaller values are included in the message body, which avoids reading the data from storage. The message data can also be configured to _not_ write data under the threshold to the repository. By default, data is still also written to the repository so that consumers that only read message data from the repository keep working.

If every consumer reads inline message data, change the default so that data sizes under the threshold are not written to the repository.

To configure the threshold, and to optionally turn off storage of data sizes under the threshold:

```csharp
// the default value is 4096
MessageDataDefaults.Threshold = 8192;

// to disable writing to the repository for sizes under the threshold
// defaults to true
MessageDataDefaults.AlwaysWriteToRepository = false;
```

## Repositories

MessageTransit includes several message data repositories.

| Name                              | Description                                                                                  |
| :-------------------------------- | :------------------------------------------------------------------------------------------- |
| InMemoryMessageDataRepository     | Entirely in memory, meant for unit testing                                                   |
| FileSystemMessageDataRepository   | Writes message data to the file system, which may be a network drive or other shared storage |
| MongoDbMessageDataRepository      | Stores message data using MongoDB's GridFS                                                   |
| AzureStorageMessageDataRepository | Stores message data using Azure Blob Storage (not yet published)                             |
| AmazonS3MessageDataRepository     | Stores message data in an Amazon S3 bucket (`MessageTransit.AmazonS3`)                       |
| EncryptedMessageDataRepository    | Adds encryption to any other message data repository                                         |

### File System

To configure the file system message data repository:

```csharp
IMessageDataRepository CreateRepository(string path)
{
    var dataDirectory = new DirectoryInfo(path);

    return new FileSystemMessageDataRepository(dataDirectory);
}
```

### MongoDB

> [MessageTransit.MongoDb](https://www.nuget.org/packages/MessageTransit.MongoDb/)

To configure the MongoDB GridFS message data repository, follow the example shown below.

```csharp
IMessageDataRepository CreateRepository(string connectionString, string databaseName)
{
    return new MongoDbMessageDataRepository(connectionString, databaseName);
}
```

### Amazon S3

> [MessageTransit.AmazonS3](https://www.nuget.org/packages/MessageTransit.AmazonS3/)

To store message data in an Amazon S3 bucket, use the `AmazonS3` repository selector. When the bus starts, the repository creates the bucket if it does not exist.

```csharp
services.AddMessageTransit(x =>
{
    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.UseMessageData(s => s.AmazonS3("message-data"));

        cfg.ConfigureEndpoints(context);
    });
});
```

### Azure Storage

> [!WARNING]
> `MessageTransit.Azure.Storage` is not yet published on NuGet.org. To use it, [build the packages from source](https://github.com/JacobChwastek/MessageTransit#build-source-and-local-packages).

NuGet package: `MessageTransit.Azure.Storage` (not yet published)

An Azure Cloud Storage account can be used to store message data. To configure Azure storage, first create the BlobServiceClient object using your connection string, and then use the extension method to create the repository as shown below. You can replace `message-data` with the desired container name. You can set the `compress` flag to true to compress your blob files as `.gz` files, helping reduce cloud storage costs. The consumer side will automatically detect and decompress the `.gz` files.

```csharp
var client = new BlobServiceClient("<storage account connection string>");
_repository = client.CreateMessageDataRepository("message-data", compress: true);
```
