# PostgreSQL Quick Start

This tutorial will get you from zero to up and running with [PostgreSQL](../documentation/transports/sql.md) and MessageTransit.

## Prerequisites

> [!NOTE]
> The following instructions assume you are starting from a completed [In-Memory Quick Start](in-memory.md)

This example requires the following:

- the .NET 10 SDK
- a working Docker installation

## Run PostgreSQL

For this quick start, run the [official PostgreSQL image](https://hub.docker.com/_/postgres), which supports x64 and ARM64. The image needs a superuser password; this command creates the superuser that the transport uses to run its migrations, with the credentials configured below:

```bash
$ docker run -p 5432:5432 -e POSTGRES_USER=migration-user -e 'POSTGRES_PASSWORD=H4rderTooGu3ss!!' postgres
```

When the application starts, MessageTransit signs in as this user to create the `sample` database, the `transport` role and the `transport-user` login. Once the container is up and running you can use your preferred tool to browse into the database.

## Configure PostgreSQL

Add the _MessageTransit.SqlTransport.PostgreSQL_ package to the project.

```bash
$ dotnet add package MessageTransit.SqlTransport.PostgreSQL
```

### Edit Program.cs

In `Program.cs`, change `UsingInMemory` to `UsingPostgres` as shown below. The rest of the file stays the same.

```csharp
builder.Services.AddOptions<SqlTransportOptions>().Configure(options =>
{
    options.Host = "localhost";
    options.Database = "sample";
    options.Schema = "transport";
    options.Role = "transport";
    options.Username = "transport-user";
    options.Password = "H4rd2Gu3ss!";

    // credentials to run migrations
    options.AdminUsername = "migration-user";
    options.AdminPassword = "H4rderTooGu3ss!!";
});

// MessageTransit runs the migrations on start up
builder.Services.AddPostgresMigrationHostedService();

builder.Services.AddMessageTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();

    x.AddConsumers(typeof(Program).Assembly);

    x.UsingPostgres((context, cfg) =>
    {
        cfg.ConfigureEndpoints(context);
    });
});
```

| Setting         | Description                                                                               |
|-----------------|-------------------------------------------------------------------------------------------|
| `Host`          | The host to connect to. We are using `localhost` to connect to the docker container       |
| `Port`          | We are using the default `5432`, so we aren't setting it.                                 |
| `Database`      | The name of the database to connect to                                                    |
| `Schema`        | The schema to place the tables and functions inside of                                    |
| `Role`          | the role to assign for all created tables, functions, etc.                                |
| `Username`      | The username of the user to login as for normal operations                                |
| `Password`      | The password of the user to login as for normal operations                                |
| `AdminUsername` | The username of the admin user to login as when running migration commands                |
| `AdminPassword` | The password of the admin user to login as when running migration commands                |

## Run the Project

```bash
$ dotnet run
```

The output should have changed to show the message consumer generating the output (again, press Control+C to exit). Notice that the bus address now starts with _db_.

```text
info: MessageTransit[0]
      Configured endpoint getting-started, Consumer: GettingStarted.Consumers.GettingStartedConsumer
info: MessageTransit[0]
      Bus started: db://localhost/
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Development
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:49 +01:00
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:51 +01:00
```

At this point the service is connecting to PostgreSQL on _localhost_ and publishing messages which are received by the consumer.

## What is next

- [SQL transport overview](../documentation/transports/sql.md)
- [SQL transport configuration](../documentation/configuration/transports/sql.md)
