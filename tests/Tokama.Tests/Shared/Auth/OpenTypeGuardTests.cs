using System.Collections;
using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Hosting;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Auth;

/// <summary>
/// A request binds named values of known types, and nothing else. These tests read what every endpoint of the web host
/// binds (query, form, header, route, JSON body) and fail on two things. One: an open type, which takes any name
/// (<c>JsonElement</c>, <c>JsonNode</c>, <c>object</c>, a dictionary, a raw body), at any depth. Two: an MVC endpoint
/// that is not a page (a controller action), which they cannot read. A parameter is skipped as a service only where the
/// framework takes it from the container: in a page, when its binding source is Services; in a minimal API, when it has
/// a service attribute, or has no request attribute and its type is registered. So an <c>[AsParameters]</c> type holds
/// request values only; a service inside one is walked and may be reported. They do not see code that reads the request
/// by hand; <c>RequestReadTests</c> reports that. Custom JSON converters and model binders are for review.
/// </summary>
public sealed class OpenTypeGuardTests(TestDb db) : IClassFixture<TestDb>
{
    [global::Xunit.Fact]
    public async Task No_endpoint_of_the_web_host_binds_an_open_type()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();

        var found = await FindingsAsync(factory.Services);

        global::Xunit.Assert.True(found.Count == 0, string.Join('\n', found));
    }

    [global::Xunit.Fact]
    public async Task Each_way_to_bind_an_open_type_is_reported()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature());

        var found = await FindingsAsync(app.Services);

        // /zz/clean is absent: services (also as IEnumerable), the HttpContext, a cancellation token and a plain id
        // are not findings.
        global::Xunit.Assert.Equal(
            [
                "/zz/as-parameters: args.Any is an open type (JsonElement)",
                "/zz/body: body.Inner.Any is an open type (Object)",
                "/zz/derived: body.Any is an open type (Object)",
                "/zz/dictionary: body is an open type (Dictionary`2)",
                "/zz/element: body is an open type (JsonElement)",
                "/zz/enumerable-rows: rows.Any is an open type (JsonNode)",
                "/zz/enumerable: raws is an open type (JsonElement)",
                "/zz/form: form.Any is an open type (Dictionary`2)",
                "/zz/hashtable: body is an open type (Hashtable)",
                "/zz/json-include: body.Field is an open type (Object)",
                "/zz/json-include: body.Hidden is an open type (Object)",
                "/zz/nested-open: body.Extra is an open type (JsonNode)",
                "zz/controller: an MVC endpoint that is not a page; the guard cannot read it",
            ],
            found);
    }

    /// <summary>"route: finding" for every endpoint, sorted.</summary>
    private static async Task<List<string>> FindingsAsync(IServiceProvider services)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (route, open) in await BoundAsync(services))
        {
            found.UnionWith(open.Select(finding => $"{route.RawText}: {finding}"));
        }

        return [.. found];
    }

    /// <summary>What each endpoint binds; a page gives one entry for itself and one for each handler.</summary>
    private static async Task<List<Bound>> BoundAsync(IServiceProvider services)
    {
        var isService = services.GetRequiredService<IServiceProviderIsService>();
        var loader = services.GetRequiredService<PageLoader>();
        var bound = new List<Bound>();
        var endpoints = services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToList();
        global::Xunit.Assert.NotEmpty(endpoints);

        foreach (var endpoint in endpoints)
        {
            var own = new Bound(endpoint.RoutePattern, []);
            bound.Add(own);
            if (endpoint.Metadata.GetMetadata<PageActionDescriptor>() is { } page)
            {
                var compiled = page as CompiledPageActionDescriptor ?? await loader.LoadAsync(page, endpoint.Metadata);
                Add(compiled.BoundProperties, own);
                foreach (var handler in compiled.HandlerMethods)
                {
                    Add(handler.Parameters, own);
                }
            }
            else if (endpoint.Metadata.GetMetadata<MethodInfo>() is { } handler)
            {
                foreach (var parameter in handler.GetParameters())
                {
                    var attributes = parameter.GetCustomAttributes().ToList();
                    if (!IsService(parameter.ParameterType, attributes, isService))
                    {
                        Walk(parameter.Name!, parameter.ParameterType, own.Open, []);
                    }
                }
            }
            else if (endpoint.Metadata.GetMetadata<ActionDescriptor>() is not null)
            {
                own.Open.Add("an MVC endpoint that is not a page; the guard cannot read it");
            }
        }

        return bound;
    }

    // MVC binds every other parameter and property from the request, IEnumerable<T> included.
    private static void Add(IEnumerable<ParameterDescriptor> parameters, Bound to)
    {
        foreach (var bound in parameters.Where(b => b.BindingInfo?.BindingSource != BindingSource.Services))
        {
            Walk(bound.Name, bound.ParameterType, to.Open, []);
        }
    }

    /// <summary>
    /// True when a minimal API takes the parameter from the container: it has a service attribute, or it has no request
    /// attribute and its type is registered. The container reports every <c>IEnumerable&lt;T&gt;</c> as registered, so
    /// the type alone never decides.
    /// </summary>
    private static bool IsService(Type type, List<Attribute> attributes, IServiceProviderIsService isService) =>
        attributes.Any(a => a is IFromServiceMetadata or FromKeyedServicesAttribute)
        || (!attributes.Any(a => a is IFromBodyMetadata or IFromFormMetadata or IFromHeaderMetadata or IFromQueryMetadata or IFromRouteMetadata or AsParametersAttribute)
            && isService.IsService(type));

    /// <summary>
    /// Walks a bound type as model binding and JSON do: inside arrays and generic types, through the public properties
    /// and the <c>[JsonInclude]</c> members of Tokama types, and into <c>[JsonDerivedType]</c> types.
    /// </summary>
    private static void Walk(string path, Type type, List<string> open, HashSet<Type> seen)
    {
        if (IsOpen(type))
        {
            open.Add($"{path} is an open type ({type.Name})");
            return;
        }

        foreach (var inner in type.IsArray ? [type.GetElementType()!] : type.GetGenericArguments())
        {
            Walk(path, inner, open, seen);
        }

        if (type.IsArray || type.Namespace?.StartsWith("Tokama", StringComparison.Ordinal) != true || !seen.Add(type))
        {
            return;
        }

        foreach (var derived in type.GetCustomAttributes<JsonDerivedTypeAttribute>(inherit: false))
        {
            Walk(path, derived.DerivedType, open, seen);
        }

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        foreach (var member in type.GetMembers(Any))
        {
            var memberType = member switch
            {
                PropertyInfo p when p.GetAccessors().Length > 0 || p.IsDefined(typeof(JsonIncludeAttribute)) => p.PropertyType,
                FieldInfo f when f.IsDefined(typeof(JsonIncludeAttribute)) => f.FieldType,
                _ => null,
            };
            if (memberType is not null)
            {
                Walk($"{path}.{member.Name}", memberType, open, seen);
            }
        }
    }

    /// <summary>A type that takes any name from the request: untyped JSON, <c>object</c>, a raw body, any keyed collection.</summary>
    private static bool IsOpen(Type type) =>
        type == typeof(object) || type == typeof(JsonElement) || type == typeof(JsonDocument) || type == typeof(PipeReader)
        || typeof(JsonNode).IsAssignableFrom(type) || typeof(Stream).IsAssignableFrom(type) || typeof(IDictionary).IsAssignableFrom(type)
        || type.GetInterfaces().Append(type).Any(i =>
            i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)
            && i.GetGenericArguments()[0] is { IsGenericType: true } pair && pair.GetGenericTypeDefinition() == typeof(KeyValuePair<,>));

    private sealed record Bound(RoutePattern Route, List<string> Open);

    private sealed class ProbeFeature : IFeature
    {
        public void AddServices(FeatureContext context)
        {
            context.Services.AddSingleton<ProbeStore>();
            context.Services.AddControllers().AddApplicationPart(typeof(OpenTypeGuardProbeController).Assembly);
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            // Open types, as a parameter.
            endpoints.MapPost("/zz/element", (JsonElement body) => Results.Ok(body.ValueKind));
            endpoints.MapPost("/zz/dictionary", (Dictionary<string, long> body) => Results.Ok(body.Count));
            endpoints.MapPost("/zz/hashtable", (Hashtable body) => Results.Ok(body.Count));

            // Inside a type: a body, an array, [AsParameters], a form, a derived type, [JsonInclude] members.
            endpoints.MapPost("/zz/nested-open", (ProbeOpen body) => Results.Ok(body.Title));
            endpoints.MapPost("/zz/body", (ProbeBody body) => Results.Ok(body.Title));
            endpoints.MapPost("/zz/as-parameters", ([AsParameters] ProbeArgs args) => Results.Ok(args.Any.ValueKind));
            endpoints.MapPost("/zz/form", ([FromForm] ProbeForm form) => Results.Ok(form.Title)).DisableAntiforgery();
            endpoints.MapPost("/zz/derived", (ProbeBase body) => Results.Ok(body.Title));
            endpoints.MapPost("/zz/json-include", (ProbeInclude body) => Results.Ok(body.Title));

            // The container reports every IEnumerable<T> as a service.
            endpoints.MapPost("/zz/enumerable", ([FromBody] IEnumerable<JsonElement> raws) => Results.Ok(raws.Count()));
            endpoints.MapPost("/zz/enumerable-rows", ([FromBody] IEnumerable<ProbeRow> rows) => Results.Ok(rows.Count()));

            // A controller.
            endpoints.MapControllers();

            endpoints.MapGet(
                "/zz/clean/{id:long}",
                (long id, ProbeStore store, IEnumerable<ProbeStore> all, [FromServices] IEnumerable<ProbeStore> again, HttpContext context, CancellationToken ct) =>
                    Results.Ok(id + store.Seen.Count + all.Count() + again.Count() + context.Response.StatusCode + ct.GetHashCode()));
        }
    }

    private sealed class ProbeStore
    {
        public List<long> Seen { get; } = [];
    }

    private sealed record ProbeBody(string Title, ProbeInner[] Inner);

    private sealed record ProbeInner(object Any);

    private sealed record ProbeRow(JsonNode Any);

    private sealed record ProbeOpen(string Title, JsonNode? Extra);

    private sealed record ProbeArgs([FromBody] JsonElement Any);

    private sealed class ProbeForm
    {
        public string? Title { get; init; }

        public Dictionary<string, string>? Any { get; init; }
    }

    [JsonDerivedType(typeof(ProbeDerived), "derived")]
    private record ProbeBase(string Title);

    private sealed record ProbeDerived(string Title, object Any) : ProbeBase(Title);

    private sealed class ProbeInclude
    {
        public string? Title { get; init; }

        [JsonInclude]
        internal object Field = 1;

        [JsonInclude]
        internal object? Hidden { get; init; }
    }
}

/// <summary>A controller action for <c>ProbeFeature</c>. MVC finds only public top-level controllers.</summary>
[ApiController]
public sealed class OpenTypeGuardProbeController : ControllerBase
{
    [HttpGet("/zz/controller")]
    public IActionResult Get([FromQuery] long id) => Ok(id);
}
