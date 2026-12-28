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
/// No request ever carries a profile id or a user id: a page or endpoint gets them from <c>ICurrentUser</c> and
/// <c>ProfileLookup</c>. These tests read what every endpoint of the web host binds (route, query, form, header, JSON
/// body) and fail on three things. One: a name that contains "profile" or "userid" (letters and digits only, any case),
/// as the request spells it (<c>Name = "..."</c> on a binding attribute, <c>[JsonPropertyName]</c>) and as C# spells
/// it, at any depth. Two: an open type, which takes any name (<c>JsonElement</c>, <c>JsonNode</c>, <c>object</c>, a
/// dictionary, a raw body). Three: an MVC endpoint that is not a page (a controller action), which they cannot read.
/// A parameter is skipped as a service only where the framework takes it from the container: in a page, when its
/// binding source is Services; in a minimal API, when it has a service attribute, or has no request attribute and its
/// type is registered. So an <c>[AsParameters]</c> type holds request values only; a service inside one is walked and
/// may be reported. They read names, not intent: an id bound as <c>pid</c> or <c>id</c> passes, so review still
/// applies. They do not see code that reads the request by hand; <c>RequestReadTests</c> reports that. Custom JSON
/// converters and model binders are for review.
/// </summary>
public sealed class ProfileIdGuardTests(TestDb db) : IClassFixture<TestDb>
{
    [global::Xunit.Fact]
    public async Task No_endpoint_of_the_web_host_binds_an_owner_id_or_an_open_type()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();

        var found = await FindingsAsync(factory.Services);

        global::Xunit.Assert.True(found.Count == 0, string.Join('\n', found));
    }

    [global::Xunit.Fact]
    public async Task Each_way_to_bind_an_owner_id_or_an_open_type_is_reported()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature());

        var found = await FindingsAsync(app.Services);

        // /zz/clean is absent: services (also as IEnumerable), the HttpContext, a cancellation token and a plain id
        // are not findings.
        global::Xunit.Assert.Equal(
            [
                "/zz/as-parameters: args.profileId",
                "/zz/body: body.Inner.ProfileId",
                "/zz/derived: body.ProfileId",
                "/zz/dictionary: body is an open type (Dictionary`2)",
                "/zz/element: body is an open type (JsonElement)",
                "/zz/enumerable-rows: rows.ProfileId",
                "/zz/enumerable: profileIds",
                "/zz/form: form.profileId",
                "/zz/hashtable: body is an open type (Hashtable)",
                "/zz/header: X-Profile",
                "/zz/json-include: body.OwnerUserId",
                "/zz/json-include: body.ProfileId",
                "/zz/json-name: body.profileId",
                "/zz/nested-open: body.Extra is an open type (JsonNode)",
                "/zz/query: profile",
                "/zz/route/{profileId:long}: profileId",
                "/zz/user-body: body.UserId",
                "/zz/user-query: user_id",
                "/zz/user/{userId:long}: userId",
                "zz/controller: an MVC endpoint that is not a page; the guard cannot read it",
            ],
            found);
    }

    /// <summary>"route: finding" for every endpoint, sorted.</summary>
    private static async Task<List<string>> FindingsAsync(IServiceProvider services)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (route, _, names, open) in await BoundAsync(services))
        {
            found.UnionWith(names.Select(n => n.Name).Where(IsOwnerName).Concat(open).Select(finding => $"{route.RawText}: {finding}"));
        }

        return [.. found];
    }

    /// <summary>
    /// "who name" for every bound value that names a row: a route value, a <c>long</c> or <c>Guid</c>, or a name that
    /// ends in id, key or token. "who" is the method and route, for a page also its handler. An id under another name
    /// and type is not seen.
    /// </summary>
    internal static async Task<List<string>> BoundIdsAsync(IServiceProvider services)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (route, who, names, _) in await BoundAsync(services))
        {
            found.UnionWith(names.Where(n => IsId(route, n.Name, n.Type)).Select(n => $"{who} {n.Name}"));
        }

        return [.. found];
    }

    private static readonly string[] _idEndings = ["id", "ids", "key", "keys", "token", "tokens"];

    private static bool IsId(RoutePattern route, string name, Type type)
    {
        var element = type;
        while (element.IsArray || element.IsGenericType)
        {
            element = element.IsArray ? element.GetElementType()! : element.GetGenericArguments()[0];
        }
        var last = name[(name.LastIndexOf('.') + 1)..];
        return route.GetParameter(name) is not null || element == typeof(long) || element == typeof(Guid)
            || _idEndings.Any(end => last.EndsWith(end, StringComparison.OrdinalIgnoreCase));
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
            var route = endpoint.RoutePattern.RawText!.TrimStart('/');
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
            var own = new Bound(
                endpoint.RoutePattern, $"{(methods is { Count: > 0 } ? string.Join(',', methods) : "*")} {route}",
                [.. endpoint.RoutePattern.Parameters.Select(p => (p.Name, typeof(string)))], []);
            bound.Add(own);
            if (endpoint.Metadata.GetMetadata<PageActionDescriptor>() is { } page)
            {
                var compiled = page as CompiledPageActionDescriptor ?? await loader.LoadAsync(page, endpoint.Metadata);
                Add(compiled.BoundProperties, own);
                foreach (var handler in compiled.HandlerMethods)
                {
                    var one = new Bound(
                        endpoint.RoutePattern, $"{handler.HttpMethod!.ToUpperInvariant()} {route}{(handler.Name is null ? "" : "?" + handler.Name)}",
                        [], []);
                    Add(handler.Parameters, one);
                    bound.Add(one);
                }
            }
            else if (endpoint.Metadata.GetMetadata<MethodInfo>() is { } handler)
            {
                foreach (var parameter in handler.GetParameters())
                {
                    var attributes = parameter.GetCustomAttributes().ToList();
                    if (!IsService(parameter.ParameterType, attributes, isService))
                    {
                        AddNames(WireNames(parameter.Name!, attributes), parameter.ParameterType, own);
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
            string?[] own = [bound.Name, bound.BindingInfo?.BinderModelName];
            AddNames(own.OfType<string>(), bound.ParameterType, to);
        }
    }

    /// <summary>True for "profileId", "X-Profile", "user_id" and "Input.UserId": without punctuation, the name contains PROFILE or USERID.</summary>
    private static bool IsOwnerName(string name)
    {
        var flat = string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();
        return flat.Contains("PROFILE", StringComparison.Ordinal) || flat.Contains("USERID", StringComparison.Ordinal);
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

    /// <summary>Adds the names of one parameter or bound property and of everything below it.</summary>
    private static void AddNames(IEnumerable<string> own, Type type, Bound to)
    {
        var ownNames = own.ToList();
        to.Names.AddRange(ownNames.Select(name => (name, type)));
        Walk(ownNames[0], type, to.Names, to.Open, []);
    }

    /// <summary>The name C# gives a parameter or property, then each name a binding or JSON attribute gives it.</summary>
    private static IEnumerable<string> WireNames(string name, IEnumerable<Attribute> attributes)
    {
        var all = attributes.ToList();
        return all.OfType<IModelNameProvider>().Select(a => a.Name)
            .Concat(all.OfType<JsonPropertyNameAttribute>().Select(a => a.Name))
            .OfType<string>()
            .Prepend(name);
    }

    /// <summary>
    /// Walks a bound type as model binding and JSON do: inside arrays and generic types, through the constructor
    /// parameters, the public properties and the <c>[JsonInclude]</c> members of Tokama types, and into
    /// <c>[JsonDerivedType]</c> types.
    /// </summary>
    private static void Walk(string path, Type type, List<(string Name, Type Type)> names, List<string> open, HashSet<Type> seen)
    {
        if (IsOpen(type))
        {
            open.Add($"{path} is an open type ({type.Name})");
            return;
        }

        foreach (var inner in type.IsArray ? [type.GetElementType()!] : type.GetGenericArguments())
        {
            Walk(path, inner, names, open, seen);
        }

        if (type.IsArray || type.Namespace?.StartsWith("Tokama", StringComparison.Ordinal) != true || !seen.Add(type))
        {
            return;
        }

        foreach (var derived in type.GetCustomAttributes<JsonDerivedTypeAttribute>(inherit: false))
        {
            Walk(path, derived.DerivedType, names, open, seen);
        }

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        foreach (var parameter in type.GetConstructors(Any).SelectMany(c => c.GetParameters()))
        {
            names.AddRange(WireNames(parameter.Name!, parameter.GetCustomAttributes()).Select(n => ($"{path}.{n}", parameter.ParameterType)));
        }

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
                names.AddRange(WireNames(member.Name, member.GetCustomAttributes()).Select(n => ($"{path}.{n}", memberType)));
                Walk($"{path}.{member.Name}", memberType, names, open, seen);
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

    private sealed record Bound(RoutePattern Route, string Who, List<(string Name, Type Type)> Names, List<string> Open);

    private sealed class ProbeFeature : IFeature
    {
        public void AddServices(FeatureContext context)
        {
            context.Services.AddSingleton<ProbeStore>();
            context.Services.AddControllers().AddApplicationPart(typeof(ProfileIdGuardProbeController).Assembly);
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            // Names that hold a profile id.
            endpoints.MapGet("/zz/route/{profileId:long}", (long profileId) => Results.Ok(profileId));
            endpoints.MapGet("/zz/query", (long? profile) => Results.Ok(profile));
            endpoints.MapGet("/zz/header", ([FromHeader(Name = "X-Profile")] string? value) => Results.Ok(value));
            endpoints.MapPost("/zz/body", (ProbeBody body) => Results.Ok(body.Title));

            // Open types, as a parameter and inside a body.
            endpoints.MapPost("/zz/element", (JsonElement body) => Results.Ok(body.ValueKind));
            endpoints.MapPost("/zz/dictionary", (Dictionary<string, long> body) => Results.Ok(body.Count));
            endpoints.MapPost("/zz/nested-open", (ProbeOpen body) => Results.Ok(body.Title));

            // The request's name is not the C# name.
            endpoints.MapPost("/zz/json-name", (ProbeJsonName body) => Results.Ok(body.Pid));
            endpoints.MapGet("/zz/as-parameters", ([AsParameters] ProbeArgs args) => Results.Ok(args.Id));
            endpoints.MapPost("/zz/form", ([FromForm] ProbeForm form) => Results.Ok(form.Pid)).DisableAntiforgery();
            endpoints.MapPost("/zz/derived", (ProbeBase body) => Results.Ok(body.Title));

            // User ids.
            endpoints.MapGet("/zz/user/{userId:long}", (long userId) => Results.Ok(userId));
            endpoints.MapGet("/zz/user-query", ([FromQuery(Name = "user_id")] long owner) => Results.Ok(owner));
            endpoints.MapPost("/zz/user-body", (ProbeUser body) => Results.Ok(body.UserId));

            // The container reports every IEnumerable<T> as a service.
            endpoints.MapPost("/zz/enumerable", ([FromBody] IEnumerable<long> profileIds) => Results.Ok(profileIds.Count()));
            endpoints.MapPost("/zz/enumerable-rows", ([FromBody] IEnumerable<ProbeInner> rows) => Results.Ok(rows.Count()));

            // A controller, a non-generic dictionary, [JsonInclude] members.
            endpoints.MapControllers();
            endpoints.MapPost("/zz/hashtable", (Hashtable body) => Results.Ok(body.Count));
            endpoints.MapPost("/zz/json-include", (ProbeInclude body) => Results.Ok(body.OwnerUserId));

            endpoints.MapGet(
                "/zz/clean/{id:long}",
                (long id, ProbeStore store, IEnumerable<ProbeStore> all, [FromServices] IEnumerable<ProbeStore> again, HttpContext context, CancellationToken ct) =>
                    Results.Ok(id + store.Profiles.Count + all.Count() + again.Count() + context.Response.StatusCode + ct.GetHashCode()));
        }
    }

    private sealed class ProbeStore
    {
        public List<long> Profiles { get; } = [];
    }

    private sealed record ProbeBody(string Title, ProbeInner[] Inner);

    private sealed record ProbeInner(long ProfileId);

    private sealed record ProbeOpen(string Title, JsonNode? Extra);

    private sealed record ProbeJsonName([property: JsonPropertyName("profileId")] long Pid);

    private sealed record ProbeArgs([FromQuery(Name = "profileId")] long Id);

    private sealed class ProbeForm
    {
        [FromForm(Name = "profileId")]
        public long Pid { get; init; }
    }

    [JsonDerivedType(typeof(ProbeDerived), "derived")]
    private record ProbeBase(string Title);

    private sealed record ProbeDerived(string Title, long ProfileId) : ProbeBase(Title);

    private sealed record ProbeUser(long UserId);

    private sealed class ProbeInclude
    {
        [JsonInclude]
        internal long OwnerUserId = 1;

        [JsonInclude]
        internal long ProfileId { get; init; }
    }
}

/// <summary>A controller action for <c>ProbeFeature</c>. MVC finds only public top-level controllers.</summary>
[ApiController]
public sealed class ProfileIdGuardProbeController : ControllerBase
{
    [HttpGet("/zz/controller")]
    public IActionResult Get([FromQuery] long profileId) => Ok(profileId);
}
