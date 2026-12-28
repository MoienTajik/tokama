using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Hosting;

public sealed class WebBodyLimitTests(TestDb db) : IClassFixture<TestDb>
{
    // Over Kestrel: the test server does not enforce a body limit.
    [Fact]
    public async Task A_body_over_2_MB_is_413()
    {
        await using var factory = new TokamaWebFactory(
            db.ConnectionString, testServices: services => services.AddSingleton<IStartupFilter, ReadWholeBody>());
        factory.UseKestrel(0);
        factory.StartServer();
        var address = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient(new SocketsHttpHandler()) { BaseAddress = new Uri(address) };

        async Task<HttpStatusCode> PostAsync(int bytes)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, ReadWholeBody.Path)
            {
                Content = new ByteArrayContent(new byte[bytes]),
            };
            request.Headers.ExpectContinue = true;
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await PostAsync(2 * 1024 * 1024));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await PostAsync((2 * 1024 * 1024) + 1));
    }

    // Reads every byte, ahead of the app. The limit is Kestrel's, so it holds for whatever reads the body: a page
    // does not always show that it could not.
    private sealed class ReadWholeBody : IStartupFilter
    {
        public const string Path = "/read-whole-body";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map(Path, branch => branch.Run(context => context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted)));
            next(app);
        };
    }
}
