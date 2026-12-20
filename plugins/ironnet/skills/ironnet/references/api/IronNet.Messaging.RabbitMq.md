<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Messaging.RabbitMq

## Registration

- `IServiceCollection AddIronNetRabbitMqPublisher(this IServiceCollection services, IConfiguration configuration)`: Integration events of the outbox go to RabbitMQ (call AddIronNetOutbox too).
- `IServiceCollection AddIronNetRabbitMqConsumer<TContext>(this IServiceCollection services, IConfiguration configuration)`: Consumes the configured queue into the inbox (call AddIronNetInbox<TContext> with the events).
