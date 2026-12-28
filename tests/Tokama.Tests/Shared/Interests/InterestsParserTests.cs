using Tokama.Shared.Interests;

namespace Tokama.Tests.Shared.Interests;

public sealed class InterestsParserTests
{
    private const string _rulesMd =
        "# My reading interests\n"
        + "- [high] Urban beekeeping: hive health, swarm control.\n"
        + "- [med] Timber framing: joints and loads.\n"
        + "- [low] News about .BEAM, Nomad and Oracle Forms.\n";

    private static string Show(InterestTopic t) => $"{t.Name}|{t.Weight}|{t.GroupKey ?? "null"}";

    public static TheoryData<string, string[]> TopicCases() => new()
    {
        { _rulesMd, ["Urban beekeeping|high|my-reading-interests", "Timber framing|med|my-reading-interests",
            "News about .BEAM, Nomad and Oracle Forms|low|my-reading-interests"] },
        { "- [high]   AI   agent security  : x", ["AI   agent security|high|null"] },
        { "- [high] No colon here", ["No colon here|high|null"] },
        { "- [high] Ends with period.", ["Ends with period|high|null"] },
        { "- [high] Two dots..: x", ["Two dots|high|null"] },
        { "- [low] Misc tools etc...", ["Misc tools etc|low|null"] },
        { "  - [high] Indented: x", [] },
        { "- [HIGH] Upper: x", [] },
        { "-[high] NoSpace: x", [] },
        { "- [medium] Medium: x", ["Medium|med|null"] },
        { "- [high] : empty", [] },
        { "- [high]    : x", [] },
        { "# G\r\n- [high] A: x\r\n- [low] B\r\n", ["A|high|g", "B|low|g"] },
    };

    [Theory]
    [MemberData(nameof(TopicCases))]
    public void Topic_lines_are_read_as_the_python_reference_reads_them(string text, string[] expected) =>
        Assert.Equal(expected, InterestsParser.Parse(text).Topics.Select(Show));

    private static string Many(int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"# Group {i}\n- [high] Topic {i}\n"));

    public static TheoryData<string, string[], string[]> HeadingCases()
    {
        var data = new TheoryData<string, string[], string[]>();
        for (var level = 1; level <= 6; level++)
        {
            data.Add(new string('#', level) + " Level\n- [high] A", ["level=Level"], ["level"]);
        }

        data.Add("####### Seven\n- [high] A", [], ["null"]);
        data.Add("## Tools ###\n- [high] A", ["tools=Tools"], ["tools"]);
        data.Add("## Tools\t##\t\n- [high] A", ["tools=Tools"], ["tools"]);
        data.Add("## a ##  ##\n- [high] A", ["a=a ##"], ["a"]);
        data.Add("## # #\n- [high] A", ["group=#"], ["group"]);
        data.Add("##   \n- [high] A", [], ["null"]);
        data.Add("## .NET & C#\n- [high] A", ["net-c=.NET & C#"], ["net-c"]);
        data.Add("## C# ##\n- [high] A", ["c=C#"], ["c"]);
        data.Add("## a #b\n- [high] A", ["a-b=a #b"], ["a-b"]);
        data.Add("## ###\n- [high] A", ["group=###"], ["group"]);
        data.Add("# Real\n## \u200B\n- [high] A", ["real=Real"], ["real"]);
        data.Add("#NoSpace\n- [high] A", [], ["null"]);
        data.Add("- [high] A\n# G\n- [high] B", ["g=G"], ["null", "g"]);
        data.Add("# AI\n- [high] A\n# Security\n- [high] B\n# ai\n- [high] C",
            ["ai=AI", "security=Security"], ["ai", "security", "ai"]);
        data.Add("# AI\n# Security\n- [high] A\n# AI\n- [high] B", ["security=Security", "ai=AI"], ["security", "ai"]);
        data.Add("# A B\n- [high] X\n# A-B\n- [high] Y", ["a-b=A B", "a-b-2=A-B"], ["a-b", "a-b-2"]);
        data.Add("# All\n- [high] X\n# Not picked\n- [high] Y\n# Other\n- [high] Z",
            ["t-all=All", "t-not-picked=Not picked", "t-other=Other"], ["t-all", "t-not-picked", "t-other"]);
        data.Add("# All\n- [high] X\n# T all\n- [high] Y", ["t-all=All", "t-all-2=T all"], ["t-all", "t-all-2"]);
        data.Add("# T-All\n- [high] X\n# All\n- [high] Y", ["t-all=T-All", "t-all-2=All"], ["t-all", "t-all-2"]);
        data.Add("# 人工智能\n- [high] X", ["人工智能=人工智能"], ["人工智能"]);
        data.Add("# 🚀\n- [high] X\n# 🔥\n- [high] Y", ["group=🚀", "group-2=🔥"], ["group", "group-2"]);
        data.Add("# Group\n- [high] X\n# 🚀\n- [high] Y", ["group=Group", "group-2=🚀"], ["group", "group-2"]);
        data.Add("# Empty\n# Real\n- [high] X", ["real=Real"], ["real"]);
        data.Add("# Platform engineering and site reliability for large teams\n- [high] X",
            ["platform-engineering-and-site=Platform engineering and site…"], ["platform-engineering-and-site"]);
        data.Add("# Abcdefghijklmnopqrstuvwxyz abcdefghij\n- [high] X\n# Abcdefghijklmnopqrstuvwxyz abcdefghij!\n- [high] Y",
            ["abcdefghijklmnopqrstuvwxyz-abcde=Abcdefghijklmnopqrstuvwxyz abcdefghij",
             "abcdefghijklmnopqrstuvwxyz-abc-2=Abcdefghijklmnopqrstuvwxyz abcdefghij!"],
            ["abcdefghijklmnopqrstuvwxyz-abcde", "abcdefghijklmnopqrstuvwxyz-abc-2"]);
        data.Add("# \U00020000 x\n- [high] A", ["\U00020000-x=\U00020000 x"], ["\U00020000-x"]);
        var twentyNine = new string('a', 29);
        data.Add($"# {twentyNine} bc\n- [high] X\n# {twentyNine} bc!\n- [high] Y",
            [$"{twentyNine}-bc={twentyNine} bc", $"{twentyNine}-2={twentyNine} bc!"], [$"{twentyNine}-bc", $"{twentyNine}-2"]);
        var thirtyOne = new string('a', 31);
        data.Add($"# {thirtyOne} b\n- [high] X", [$"{thirtyOne}={thirtyOne} b"], [thirtyOne]);
        return data;
    }

    [Theory]
    [MemberData(nameof(HeadingCases))]
    public void Headings_become_groups_with_short_unique_keys(string text, string[] groups, string[] topicKeys)
    {
        var parsed = InterestsParser.Parse(text);

        Assert.Equal(groups, parsed.Groups.Select(g => $"{g.Key}={g.Label}"));
        Assert.Equal(topicKeys, parsed.Topics.Select(t => t.GroupKey ?? "null"));

        string[] reserved = ["all", "other", "earlier", "read", "not-picked", "saved"];
        foreach (var group in parsed.Groups)
        {
            Assert.InRange(group.Key.EnumerateRunes().Count(), 1, 32);
            Assert.False(group.Key.StartsWith('-') || group.Key.EndsWith('-'), group.Key);
            Assert.DoesNotContain(group.Key, reserved);
        }

        Assert.Equal(parsed.Groups.Count, parsed.Groups.Select(g => g.Key).Distinct().Count());
    }

    [Fact]
    public void Twelve_headings_are_fine_and_thirteen_are_a_problem()
    {
        var twelve = InterestsParser.Parse(Many(12));
        Assert.Equal(12, twelve.Groups.Count);
        Assert.Empty(twelve.Problems);

        var thirteen = InterestsParser.Parse(Many(13));
        Assert.Equal(
            ["Use at most 12 headings above topic lines (found 13). Each one becomes a tab on your digest."],
            thirteen.Problems.Select(p => p.Message));
    }

    public static TheoryData<string, string[]> StackCases() => new()
    {
        { "- Production stack: .BEAM/F#, Nomad, Oracle Forms and Zabbix.\n"
            + "- [high] Actively exploited vulnerabilities (public list) and serious issues that affect .BEAM, Erlang or our dependencies.\n",
          [".BEAM", "F#", "Nomad", "Oracle Forms", "Zabbix", "Erlang"] },
        { "Production stack: Go and Rust. We also use Java.\n- [high] X: y", ["Go", "Rust"] },
        { "Production stack: Our infra, Go, Go and our stuff, Kubernetes\n- [high] X: y", ["Go", "Kubernetes"] },
        { "- [high] Actively exploited vulnerabilities that affect Linux or Postgres: x", ["Linux", "Postgres"] },
        { "Production stack:\n- [high] Go, Rust: x", [] },
        { "- [high] Exploited vulnerabilities that affects Linux: x", [] },
        // "affect" terms come only from the vulnerability topic.
        { "- [high] Changes that affect Go or Rust: x", [] },
    };

    [Theory]
    [MemberData(nameof(StackCases))]
    public void Stack_terms_come_from_the_stack_line_and_the_vulnerability_topic(string text, string[] expected) =>
        Assert.Equal(expected, InterestsParser.Parse(text).StackTerms);

    public static TheoryData<string, string[]> ProblemCases() => new()
    {
        { _rulesMd, [] },
        { "", ["Add at least one topic line, like “- [high] Topic: details”."] },
        { "# Just a heading\nsome text", ["Add at least one topic line, like “- [high] Topic: details”."] },
        { "- [high] Foo: x\n- [low] foo: y\n- [med] FOO: z", ["Topic “Foo” appears twice. Keep one."] },
        { "- [high] Foo.: x\n- [low] Foo..: y", ["Topic “Foo” appears twice. Keep one."] },
        { "- [high] Actively exploited vulnerabilities in anything.\n",
          ["“Actively exploited vulnerabilities in anything” needs to know what you use. Add a line such as “Production stack: iPhone, Windows 11”."] },
        // A stack line settles it.
        { "Production stack: Go, Rust\n- [high] Actively exploited vulnerabilities in anything: x", [] },
        // The message names the first vulnerability topic.
        { "- [high] Actively exploited vulnerabilities in A: x\n- [low] Exploited vulnerabilities in B: y",
          ["“Actively exploited vulnerabilities in A” needs to know what you use. Add a line such as “Production stack: iPhone, Windows 11”."] },
        // The order is fixed: duplicate, then stack.
        { "- [high] Actively exploited vulnerabilities: x\n- [high] Foo: x\n- [low] foo: y",
          ["Topic “Foo” appears twice. Keep one.",
           "“Actively exploited vulnerabilities” needs to know what you use. Add a line such as “Production stack: iPhone, Windows 11”."] },
        // The vulnerability topic is found whatever its case.
        { "- [high] Actively Exploited Vulnerabilities: x",
          ["“Actively Exploited Vulnerabilities” needs to know what you use. Add a line such as “Production stack: iPhone, Windows 11”."] },
    };

    [Theory]
    [MemberData(nameof(ProblemCases))]
    public void Problems_tell_the_user_what_to_fix(string text, string[] expected) =>
        Assert.Equal(expected, InterestsParser.Parse(text).Problems.Select(p => p.Message));

    [Theory]
    [InlineData("spaces")]
    [InlineData("closing-runs")]
    [InlineData("hash-run")]
    [InlineData("hash-only")]
    [InlineData("stack-terms")]
    public void Hostile_long_lines_are_parsed_in_linear_time(string shape)
    {
        var text = shape switch
        {
            "spaces" => "# a" + new string(' ', 1_000_000) + "b\n- [high] A",
            "closing-runs" => "# a" + string.Concat(Enumerable.Repeat(" #", 500_000)) + "\n- [high] A",
            "hash-run" => "# a " + new string('#', 1_000_000) + "b\n- [high] A",
            "hash-only" => "# a " + new string('#', 1_000_000),
            _ => "Production stack: " + string.Join(",", Enumerable.Range(0, 200_000)) + "\n- [high] A",
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var parsed = InterestsParser.Parse(text);
        watch.Stop();

        // Wall clock on a shared machine: a loaded run has taken 6.4 s. The stack terms are many enough that searching a list
        // once per term, the likely quadratic slip there, needs about 20 s.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{shape} took {watch.ElapsedMilliseconds} ms");
        if (shape != "hash-only")
        {
            Assert.Single(parsed.Topics);
        }

        if (shape == "spaces")
        {
            Assert.Equal(["a-b=a b"], parsed.Groups.Select(g => $"{g.Key}={g.Label}"));
        }

        if (shape == "stack-terms")
        {
            Assert.Equal(200_000, parsed.StackTerms.Count);
        }
    }
}
