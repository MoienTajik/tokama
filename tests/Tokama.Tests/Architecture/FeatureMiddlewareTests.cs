using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Tokama.Shared.Hosting;

namespace Tokama.Tests.Architecture;

/// <summary>
/// <c>UseTokama</c> is the only code that builds the middleware pipeline. Slices, <c>Shared</c> and the host
/// <c>Program</c>s add no middleware, and features register no startup filter. A branch made with <c>Map</c>, <c>MapWhen</c>, <c>Use</c>,
/// <c>UseWhen</c> or <c>UseMiddleware</c> is matched before the endpoint rules, so it would be reachable without
/// signing in (the anonymous fallback endpoint comes later), and an <c>IStartupFilter</c> runs before routing and auth.
/// The IL of every method is walked opcode by opcode, and each call, <c>newobj</c> and function-pointer load that
/// touches the application builder is reported. ArchUnitNET sees type dependencies, not extension-method calls.
/// Not covered, on purpose: reflection, expression trees, <c>calli</c> and <c>IHostingStartup</c>.
/// </summary>
public sealed class FeatureMiddlewareTests
{
    private const BindingFlags _flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly _tokama = typeof(TokamaHost).Assembly;

    [global::Xunit.Fact]
    public void Only_UseTokama_touches_the_application_builder()
    {
        var root = typeof(TokamaHost).GetMethod(nameof(TokamaHost.UseTokama), BindingFlags.Public | BindingFlags.Static, [typeof(WebApplication)]);
        global::Xunit.Assert.NotNull(root);

        // Positive control: a walker that silently finds nothing must fail here.
        var own = IlWalker.Walk(root).Where(c => TouchesBuilder(c.Callee)).ToList();
        global::Xunit.Assert.Contains(own,
            c => c.Op == OpCodes.Call && c.Callee is { Name: "UseMiddleware", IsGenericMethod: true });
        global::Xunit.Assert.Contains(own, c => c.Op == OpCodes.Call && c.Callee.Name == "UseRouting");

        var allowed = UseTokamaAndItsGeneratedHelpers(root);
        var hits = AllMethods(_tokama)
            .Where(m => !allowed.Contains(Key(m)))
            .SelectMany(m => Hits(m))
            .ToList();

        global::Xunit.Assert.True(hits.Count == 0, string.Join('\n', hits));
    }

    [global::Xunit.Fact]
    public void No_slice_implements_IStartupFilter()
    {
        var types = _tokama.GetTypes()
            .Where(t => t.Namespace is { } ns && (ns == "Tokama.Features" || ns.StartsWith("Tokama.Features.", StringComparison.Ordinal)))
            .Where(t => typeof(IStartupFilter).IsAssignableFrom(t))
            .Select(t => t.FullName)
            .ToList();

        global::Xunit.Assert.Empty(types);
    }

    [global::Xunit.Fact]
    public void Features_register_no_IStartupFilter()
    {
        var features = _tokama.GetTypes()
            .Where(t => typeof(IFeature).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            .Select(t => (IFeature)Activator.CreateInstance(t)!)
            .ToArray();
        global::Xunit.Assert.NotEmpty(features);

        var without = StartupFilters();
        var with = StartupFilters(features);

        global::Xunit.Assert.True(
            without.SequenceEqual(with),
            $"Startup filters added by features: {string.Join(", ", with.Except(without))} (all with features: {string.Join(", ", with)})");
    }

    /// <summary>
    /// A feature may add authentication schemes and options, but never replace the services that decide who may do
    /// what. These registrations must be the same with and without every feature, and the only schemes a feature adds are listed.
    /// </summary>
    [global::Xunit.Fact]
    public void Features_leave_the_authorization_and_authentication_services_as_they_are()
    {
        var features = _tokama.GetTypes()
            .Where(t => typeof(IFeature).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            .Select(t => (IFeature)Activator.CreateInstance(t)!)
            .ToArray();
        var guarded = new[]
        {
            typeof(IAuthorizationHandler), typeof(IPolicyEvaluator), typeof(IAuthorizationMiddlewareResultHandler),
            typeof(IAuthorizationService), typeof(IAuthorizationPolicyProvider), typeof(IAuthenticationService),
            typeof(IAuthenticationHandlerProvider), typeof(IAuthenticationSchemeProvider), typeof(IClaimsTransformation),
        };

        var without = Baseline(guarded);
        var with = Baseline(guarded, features);

        foreach (var type in guarded)
        {
            global::Xunit.Assert.True(without[type].SequenceEqual(with[type]), $"{type.Name}: {string.Join(", ", without[type])} became {string.Join(", ", with[type])}");
        }

        global::Xunit.Assert.Equal(["tokama"], Schemes());
        global::Xunit.Assert.Equal(["tokama", "tokama-extension"], Schemes(features));
    }

    private static Dictionary<Type, string[]> Baseline(Type[] types, params IFeature[] features)
    {
        var services = Services(features);
        return types.ToDictionary(
            t => t,
            t => services.Where(d => d.ServiceType == t).Select(Describe).Order(StringComparer.Ordinal).ToArray());

        static string Describe(ServiceDescriptor d) =>
            d.IsKeyedService
                ? d.KeyedImplementationType?.FullName ?? d.KeyedImplementationInstance?.GetType().FullName ?? "(factory)"
                : d.ImplementationType?.FullName ?? d.ImplementationInstance?.GetType().FullName ?? "(factory)";
    }

    private static string[] Schemes(params IFeature[] features)
    {
        using var provider = Services(features).BuildServiceProvider();
        return [.. provider.GetRequiredService<IOptions<AuthenticationOptions>>().Value.Schemes.Select(s => s.Name).Order(StringComparer.Ordinal)];
    }

    private static IServiceCollection Services(IFeature[] features)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Tokama"] = "Host=localhost;Database=placeholder;Username=placeholder;Password=placeholder",
        });
        builder.AddTokamaWeb(features);
        return builder.Services;
    }

    [global::Xunit.Theory]
    [global::Xunit.InlineData(typeof(Tokama.Web.Program))]
    public void Host_programs_touch_the_application_builder_only_through_UseTokama(Type program)
    {
        var hits = AllMethods(program.Assembly)
            .SelectMany(m => IlWalker.Walk(m)
                .Where(c => TouchesBuilder(c.Callee))
                .Select(c => (Method: m, Call: c)))
            .ToList();

        global::Xunit.Assert.Contains(hits, h => h.Call.Callee is { Name: nameof(TokamaHost.UseTokama), DeclaringType.FullName: "Tokama.Shared.Hosting.TokamaHost" });

        var unexpected = hits
            .Where(h => !IsAllowedInHost(h.Call.Callee))
            .Select(h => Describe(h.Method, h.Call))
            .ToList();
        global::Xunit.Assert.True(unexpected.Count == 0, string.Join('\n', unexpected));
    }

    private static bool IsAllowedInHost(MethodBase callee) =>
        (callee.DeclaringType?.FullName, callee.Name) is
            ("Microsoft.AspNetCore.Builder.WebApplication", nameof(WebApplication.CreateBuilder))
            or ("Tokama.Shared.Hosting.TokamaHost", nameof(TokamaHost.UseTokama));

    private static string[] StartupFilters(params IFeature[] features)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Tokama"] = "Host=localhost;Database=placeholder;Username=placeholder;Password=placeholder",
        });
        builder.AddTokamaWeb(features);
        return [.. builder.Services
            .Where(d => d.ServiceType == typeof(IStartupFilter))
            .Select(d => d.IsKeyedService
                ? d.KeyedImplementationType?.FullName ?? d.KeyedImplementationInstance?.GetType().FullName ?? "(factory)"
                : d.ImplementationType?.FullName ?? d.ImplementationInstance?.GetType().FullName ?? "(factory)")
            .Order(StringComparer.Ordinal)];
    }

    private static List<string> Hits(MethodBase method) =>
        [.. IlWalker.Walk(method).Where(c => TouchesBuilder(c.Callee)).Select(c => Describe(method, c))];

    private static string Describe(MethodBase method, (OpCode Op, MethodBase Callee) call) =>
        $"{method.DeclaringType!.FullName}.{method.Name}: {call.Op.Name} {call.Callee.DeclaringType?.FullName}.{call.Callee.Name}";

    /// <summary>A callee touches the builder when its declaring type or any parameter type is assignable to it.</summary>
    private static bool TouchesBuilder(MethodBase callee) =>
        IsBuilder(callee.DeclaringType) || callee.GetParameters().Any(p => IsBuilder(p.ParameterType));

    private static bool IsBuilder(Type? type) =>
        type is not null
        && typeof(IApplicationBuilder).IsAssignableFrom(type.IsByRef ? type.GetElementType() : type);

    /// <summary>Every method, constructor and type initializer of every type, nested and compiler-generated ones included.</summary>
    private static IEnumerable<MethodBase> AllMethods(Assembly assembly) =>
        assembly.GetTypes()
            .SelectMany(t => t.GetMethods(_flags).Cast<MethodBase>()
                .Concat(t.GetConstructors(_flags))
                .Concat(t.TypeInitializer is null ? [] : [t.TypeInitializer]))
            .Where(m => m.GetMethodBody() is not null);

    private static (Module, int) Key(MethodBase method) => (method.Module, method.MetadataToken);

    /// <summary>
    /// <c>UseTokama</c> plus every compiler-generated method it reaches (lambdas, local functions, closures, state
    /// machines). A hand-written helper that <c>UseTokama</c> calls is not in the set and is scanned like any other.
    /// </summary>
    private static HashSet<(Module, int)> UseTokamaAndItsGeneratedHelpers(MethodBase root)
    {
        var set = new HashSet<(Module, int)> { Key(root) };
        var pending = new Stack<MethodBase>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var method = pending.Pop();
            var next = IlWalker.Walk(method)
                .Select(c => c.Callee)
                .Where(c => c.Module == root.Module && IsCompilerGenerated(c))
                .ToList();
            if (method.GetCustomAttribute<StateMachineAttribute>() is { } machine)
            {
                next.AddRange(machine.StateMachineType.GetMethods(_flags));
                next.AddRange(machine.StateMachineType.GetConstructors(_flags));
            }

            foreach (var callee in next.Where(c => set.Add(Key(c))))
            {
                pending.Push(callee);
            }
        }

        return set;
    }

    // By name only: the compiler makes every name that starts with '<', but any method can carry [CompilerGenerated].
    private static bool IsCompilerGenerated(MethodBase method)
    {
        if (method.Name.StartsWith('<'))
        {
            return true;
        }

        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
        {
            if (type.Name.StartsWith('<'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Walks the opcodes of a method body and yields every opcode that has a method token as its operand.</summary>
    internal static class IlWalker
    {
        private static readonly Dictionary<ushort, OpCode> _opCodes = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)!)
            .ToDictionary(op => unchecked((ushort)op.Value));

        public static IEnumerable<(OpCode Op, MethodBase Callee)> Walk(MethodBase method)
        {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il is null)
            {
                yield break;
            }

            var typeArgs = method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
            var methodArgs = method is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericArguments() : null;

            var i = 0;
            while (i < il.Length)
            {
                var start = i;
                ushort code = il[i++];
                if (code == 0xFE)
                {
                    code = (ushort)(0xFE00 | il[i++]);
                }

                if (!_opCodes.TryGetValue(code, out var op))
                {
                    throw new InvalidOperationException($"{method}: unknown opcode at IL_{start:x4}");
                }

                if (op.OperandType == OperandType.InlineMethod)
                {
                    // A token after an InlineMethod opcode is always a method token: a failure here is a scanner bug.
                    yield return (op, method.Module.ResolveMethod(BitConverter.ToInt32(il, i), typeArgs, methodArgs)!);
                }

                i += op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, i)),
                    _ => 4,
                };
            }
        }
    }
}
