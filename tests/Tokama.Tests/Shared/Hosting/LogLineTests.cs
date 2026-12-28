using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Tokama.Shared.Hosting;

namespace Tokama.Tests.Shared.Hosting;

/// <summary>The line the app writes outside Development, as a log collector reads it.</summary>
public sealed class LogLineTests
{
    [Fact]
    public async Task A_warning_with_an_exception_is_one_JSON_line_with_level_and_message()
    {
        // Building the pipeline reads the key ring, and /data is not this machine's to write.
        var folder = Directory.CreateTempSubdirectory("tokama-test-");
        await using var app = Tokama.Web.Program.CreateApp(
        [
            "--environment", Environments.Production,
            $"--Shared:DataFolder={folder.FullName}",
        ]);
        var services = app.Services;
        var name = services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue.FormatterName;
        var formatter = services.GetServices<ConsoleFormatter>().Single(f => f.Name == name);

        // A request scope holds the path, and a path can hold a secret. No scope is written.
        var scopes = new LoggerExternalScopeProvider();
        using var scope = scopes.Push("/probe/scope-marker");
        KeyValuePair<string, object?>[] state = [new("Count", 3), new("Level", "a \"second\"\nline")];
        var written = new StringWriter();
        formatter.Write(
            new LogEntry<KeyValuePair<string, object?>[]>(
                LogLevel.Warning, "Tokama.Probe", new EventId(7), state,
                new InvalidOperationException("first\nsecond"), (_, _) => "Pass failed"),
            scopes,
            written);

        var line = Assert.Single(written.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.DoesNotContain("scope-marker", line, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(line);
        var root = json.RootElement;
        Assert.Equal("warn", root.GetProperty("level").GetString());
        Assert.Equal("Pass failed", root.GetProperty("message").GetString());
        Assert.Equal("Tokama.Probe", root.GetProperty("Category").GetString());
        Assert.Equal(7, root.GetProperty("EventId").GetInt32());
        Assert.Contains("InvalidOperationException: first\nsecond", root.GetProperty("Exception").GetString(), StringComparison.Ordinal);
        Assert.Equal(3, root.GetProperty("State").GetProperty("Count").GetInt32());
        folder.Delete(recursive: true);
        Assert.Equal("a \"second\"\nline", root.GetProperty("State").GetProperty("Level").GetString());
    }

    // An error written as info is never found by a search for errors. An object in the state is written as its
    // text: serialized, its properties would reach the log.
    [Theory]
    [InlineData(LogLevel.Debug, "debug")]
    [InlineData(LogLevel.Information, "info")]
    [InlineData(LogLevel.Error, "error")]
    [InlineData(LogLevel.Critical, "error")]
    public void The_level_has_the_name_a_log_collector_reads_and_an_object_is_written_as_its_text(LogLevel level, string expected)
    {
        KeyValuePair<string, object?>[] state = [new("Cost", 0.0123m), new("Value", new Named("kept-out"))];
        var written = new StringWriter();
        new JsonLogFormatter().Write(
            new LogEntry<KeyValuePair<string, object?>[]>(level, "Tokama.Probe", default, state, null, (_, _) => "Probe"),
            null,
            written);

        using var json = JsonDocument.Parse(written.ToString());
        Assert.Equal(expected, json.RootElement.GetProperty("level").GetString());
        Assert.Equal(0.0123m, json.RootElement.GetProperty("State").GetProperty("Cost").GetDecimal());
        Assert.Equal("its text", json.RootElement.GetProperty("State").GetProperty("Value").GetString());
    }

    private sealed class Named(string secret)
    {
        public string Secret { get; } = secret;

        public override string ToString() => "its text";
    }
}
