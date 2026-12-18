using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using IronNet.Core.Attributes;
using MediatR;

namespace IronNet.OpenApi;

/// <summary>
/// Finds the MediatR requests an action sends: [HandlesRequest], request
/// parameters, and requests created in the action's body (its IL, and the
/// state machine of an async action).
/// </summary>
public static class RequestTypes
{
    private static readonly ConcurrentDictionary<MethodInfo, IReadOnlyList<Type>> Cache = new();
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    public static IReadOnlyList<Type> Of(MethodInfo action) => Cache.GetOrAdd(action, Find);

    private static IReadOnlyList<Type> Find(MethodInfo action)
    {
        var declared = action.GetCustomAttributes<HandlesRequestAttribute>().Select(a => a.RequestType).ToList();
        if (declared.Count > 0) return declared;

        var found = new List<Type>();
        found.AddRange(action.GetParameters().Select(p => p.ParameterType).Where(IsRequest));
        Scan(action, found);
        if (action.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is { } moveNext)
            Scan(moveNext, found);
        return found.Distinct().ToList();
    }

    private static bool IsRequest(Type type) => type is { IsAbstract: false } && typeof(IBaseRequest).IsAssignableFrom(type);

    private static void Scan(MethodInfo method, List<Type> found)
    {
        byte[]? il;
        try { il = method.GetMethodBody()?.GetILAsByteArray(); }
        catch (InvalidOperationException) { return; }
        if (il is null) return;

        var module = method.Module;
        Type[]? typeArgs = method.DeclaringType is { IsGenericType: true } t ? t.GetGenericArguments() : null;
        Type[]? methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        var i = 0;
        while (i < il.Length)
        {
            short value = il[i] == 0xFE && i + 1 < il.Length ? (short)(0xFE00 | il[i + 1]) : il[i];
            if (!OpCodesByValue.TryGetValue(value, out var op)) return; // unknown byte: stop rather than misread
            i += op.Size;
            if ((op == OpCodes.Newobj || op == OpCodes.Initobj) && i + 4 <= il.Length)
            {
                var token = BitConverter.ToInt32(il, i);
                try
                {
                    var type = op == OpCodes.Newobj
                        ? module.ResolveMethod(token, typeArgs, methodArgs)?.DeclaringType
                        : module.ResolveType(token, typeArgs, methodArgs);
                    if (type is not null && IsRequest(type)) found.Add(type);
                }
                catch (Exception ex) when (ex is ArgumentException or BadImageFormatException or TypeLoadException)
                {
                }
            }
            i += OperandSize(op, il, i);
        }
    }

    private static int OperandSize(OpCode op, byte[] il, int at) => op.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
        _ => 4
    };
}
