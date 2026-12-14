# Sagas

To understand sagas and how to create one, refer to the [Saga](../../patterns/saga/index.md) section.

## Configuring Sagas

Sagas are automatically configured when `ConfigureEndpoints` is called, which is highly recommended. The endpoint configuration can be mostly customized using either a saga definition or by specifying the endpoint configuration inline.

To manually configure a saga on a receive endpoint, use one of the following methods.

> [!WARNING]
> Manually configured receive endpoints should be configured **before** calling _ConfigureEndpoints_.

```csharp
services.AddMessageTransit(cfg => 
{
    cfg.Using[Transport]((context, transport) => 
    {
        transport.ReceiveEndpoint("manually-configured", e =>
        {
            // configure endpoint-specific settings first
            e.SomeEndpointSetting = someValue;
            
            // configure any required middleware components next
            e.UseMessageRetry(r => r.Interval(5, 1000));
            
            // configure the saga last
            e.ConfigureSaga<MySaga>(context);
        });

        // configure any remaining consumers, sagas, etc.
        transport.ConfigureEndpoints(context);
    });
})
```

#### Configuration Methods

```csharp
ConfigureSaga<T>(context);
```

Configures the saga on the receive endpoint. 

```csharp
ConfigureSaga<T>(context, saga => 
{
    // configure saga-specific middleware
});
```

Configures the saga on the receive endpoint and applies the additional saga configuration to the saga pipeline. 

```csharp
ConfigureSagas(context);
```

Configures all sagas that haven't been configured on the receive endpoint.
