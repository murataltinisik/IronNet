using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Attributes;
using IronNet.Core.Audit;
using IronNet.Core.Interfaces;
using MediatR;
using Microsoft.Extensions.Logging;

namespace IronNet.Behaviors;

/// <summary>
/// Framework audit trail for requests marked [AuditLog(action)]. After the
/// handler succeeds it builds an <see cref="AuditEntry"/> (user, API key,
/// IP, user agent, the request and, for IAuditableRequest, the before/after
/// state) and hands it to the application's <see cref="IAuditLogWriter"/>.
/// Properties marked [SensitiveData] are written as "***", at any depth.
/// <para>
/// Register it after TransactionBehavior's commit has happened, i.e. outside
/// it (AddIronNetBehaviors does), so only committed actions are audited. A
/// failing writer is logged and does not fail the user's request.
/// </para>
/// </summary>
public class AuditLogBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private const string Mask = "***";

    private static readonly AuditLogAttribute? Attribute = typeof(TRequest).GetCustomAttribute<AuditLogAttribute>(inherit: true);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
        MaxDepth = 32
    };

    private readonly IAuditLogWriter _writer;
    private readonly ICurrentUserService _currentUserService;
    private readonly IIpService _ipService;
    private readonly IApiKeyContext _apiKeyContext;
    private readonly ILogger<AuditLogBehavior<TRequest, TResponse>> _logger;

    public AuditLogBehavior(
        IAuditLogWriter writer,
        ICurrentUserService currentUserService,
        IIpService ipService,
        IApiKeyContext apiKeyContext,
        ILogger<AuditLogBehavior<TRequest, TResponse>> logger)
    {
        _writer = writer;
        _currentUserService = currentUserService;
        _ipService = ipService;
        _apiKeyContext = apiKeyContext;
        _logger = logger;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (Attribute is null) return await next(cancellationToken);

        var response = await next(cancellationToken);

        try
        {
            var auditable = request as IAuditableRequest;

            var entry = new AuditEntry
            {
                Action = Attribute.Action,
                RequestName = typeof(TRequest).Name,
                UserId = _currentUserService.IsAuthenticated ? _currentUserService.UserId : null,
                ApiKeyId = _apiKeyContext.IsAuthenticated ? _apiKeyContext.KeyId : null,
                IpAddress = _ipService.GetIpAddress(),
                UserAgent = _ipService.GetUserAgent(),
                RequestJson = ToMaskedJson(request),
                PreviousStateJson = ToMaskedJson(auditable?.PreviousState),
                CurrentStateJson = ToMaskedJson(auditable?.CurrentState)
            };

            // The action already happened: the audit write must not be cancelled with the request.
            await _writer.WriteAsync(entry, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Audit entry for {RequestName} could not be written", typeof(TRequest).Name);
        }

        return response;
    }

    /// <summary>Serializes <paramref name="value"/> and replaces every [SensitiveData] property with "***".</summary>
    public static string? ToMaskedJson(object? value)
    {
        if (value is null) return null;

        JsonNode? node = JsonSerializer.SerializeToNode(value, value.GetType(), JsonOptions);
        MaskNode(node, value.GetType(), 0);
        return node?.ToJsonString();
    }

    private static void MaskNode(JsonNode? node, Type type, int depth)
    {
        if (node is null || depth > 32) return;

        if (node is JsonArray array)
        {
            Type? elementType = type.IsArray
                ? type.GetElementType()
                : type.GetInterfaces().Append(type)
                    .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    ?.GetGenericArguments()[0];

            if (elementType is null) return;
            foreach (var item in array) MaskNode(item, elementType, depth + 1);
            return;
        }

        if (node is not JsonObject obj) return;

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!obj.ContainsKey(property.Name)) continue;

            if (property.GetCustomAttribute<SensitiveDataAttribute>() is not null)
                obj[property.Name] = Mask;
            else
                MaskNode(obj[property.Name], property.PropertyType, depth + 1);
        }
    }
}
