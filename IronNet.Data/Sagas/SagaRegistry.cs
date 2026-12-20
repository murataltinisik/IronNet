using System.Reflection;
using IronNet.Core.Sagas;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Data.Sagas;

/// <summary>The saga types found by AddIronNetSagas, by type and by stored name.</summary>
public sealed class SagaRegistry
{
    private readonly Dictionary<Type, SagaRegistration> _byType = [];
    private readonly Dictionary<string, SagaRegistration> _byName = new(StringComparer.Ordinal);

    internal void Add(Type sagaType)
    {
        if (_byType.ContainsKey(sagaType)) return;
        var dataType = sagaType.BaseTypesAndSelf()
            .First(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Saga<>))
            .GetGenericArguments()[0];
        var registration = new SagaRegistration(sagaType.FullName!, sagaType, dataType);
        _byType[sagaType] = registration;
        _byName[registration.Name] = registration;
    }

    public SagaRegistration Find(Type sagaType)
        => _byType.TryGetValue(sagaType, out var r) ? r
            : throw new InvalidOperationException($"{sagaType.Name} is not registered: pass its assembly to AddIronNetSagas.");

    public bool TryFindByName(string name, out SagaRegistration registration) => _byName.TryGetValue(name, out registration!);

    public IReadOnlyCollection<SagaRegistration> All => _byType.Values;

    /// <summary>A fresh saga (its services come from <paramref name="services"/>) and its steps.</summary>
    public SagaPlan Plan(SagaRegistration registration, IServiceProvider services)
        => ((ISaga)ActivatorUtilities.CreateInstance(services, registration.SagaType)).Plan();
}

public sealed record SagaRegistration(string Name, Type SagaType, Type DataType);

internal static class TypeExtensions
{
    public static IEnumerable<Type> BaseTypesAndSelf(this Type type)
    {
        for (Type? t = type; t is not null; t = t.BaseType) yield return t;
    }

    public static bool IsSaga(this Type type)
        => type is { IsClass: true, IsAbstract: false } && type.BaseTypesAndSelf()
            .Any(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Saga<>));
}
