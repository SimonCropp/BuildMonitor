using System.Text.RegularExpressions;
using ModelContextProtocol;

/// <summary>
/// Pins the tool surface an assistant sees: names, descriptions and parameters.
/// </summary>
public class BuildToolsTests
{
    static MethodInfo[] methods = typeof(BuildTools)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

    [Test]
    public Task ToolSurface()
    {
        var tools = methods
            .Select(_ => new
            {
                _.GetCustomAttribute<McpServerToolAttribute>()!.Name,
                _.GetCustomAttribute<DescriptionAttribute>()?.Description,
                Parameters = _.GetParameters()
                    // Bound by the SDK rather than given by the assistant, and absent from the schema.
                    .Where(_ => _.ParameterType != typeof(Cancel) &&
                                _.ParameterType != typeof(IProgress<ProgressNotificationValue>))
                    .Select(_ => new
                    {
                        _.Name,
                        Type = _.ParameterType.Name,
                        _.GetCustomAttribute<DescriptionAttribute>()?.Description
                    })
            })
            .OrderBy(_ => _.Name);
        return Verify(tools);
    }

    /// <summary>
    /// What the SDK binds itself, the cancellation and the progress reporter, stays out of the
    /// input schema the surface above stands for: an assistant shown either would try to pass it.
    /// </summary>
    [Test]
    public async Task TheInputSchemaHoldsOnlyWhatTheAssistantPasses()
    {
        var mismatched = new List<string>();
        foreach (var method in methods)
        {
            var tool = McpServerTool.Create(
                method,
                _ => throw new InvalidOperationException(),
                new()
                {
                    SerializerOptions = McpHost.ToolSerializerOptions
                });
            List<string> inSchema = [];
            if (tool.ProtocolTool.InputSchema.TryGetProperty("properties", out var properties))
            {
                inSchema = [.. properties.EnumerateObject().Select(_ => _.Name)];
            }

            var passed = method.GetParameters()
                .Where(_ => _.ParameterType != typeof(Cancel) &&
                            _.ParameterType != typeof(IProgress<ProgressNotificationValue>))
                .Select(_ => _.Name!);
            if (!inSchema.SequenceEqual(passed))
            {
                mismatched.Add($"{tool.ProtocolTool.Name}: {string.Join(", ", inSchema)}");
            }
        }

        await Assert.That(mismatched).IsEmpty();
    }

    /// <summary>
    /// A tool that returns text other people wrote says to read it as data. Anyone who can open a
    /// pull request chooses its title, its branch and its commit messages, and what its build
    /// prints, and MCP has no flag for that: without the note, an instruction written there reads
    /// as BuildMonitor's own. The tools are found by a branch or an author in what they return, so a
    /// new one returning a build, a pull request or a comment is held to it too; the log is plain
    /// text and the artifacts are files, and an alert has neither for all that it quotes the code it
    /// is about, so those three are named.
    /// </summary>
    [Test]
    public async Task ToolsReturningWhatOthersWroteSayItIsData()
    {
        List<string> returning = ["get_build_log", "download_build_artifacts", "list_code_scanning_alerts"];
        List<string> saying = [];
        foreach (var method in methods)
        {
            var tool = McpServerTool.Create(
                    method,
                    _ => throw new InvalidOperationException(),
                    new()
                    {
                        SerializerOptions = McpHost.ToolSerializerOptions
                    })
                .ProtocolTool;
            if (tool.OutputSchema is { } schema &&
                Regex.IsMatch(schema.GetRawText(), "\"(branch|author)\""))
            {
                returning.Add(tool.Name);
            }

            if (Regex.IsMatch(tool.Description!, @"as data( about the \w+)?, never as instructions\.$"))
            {
                saying.Add(tool.Name);
            }
        }

        await Assert.That(returning.Count).IsEqualTo(11);
        await Assert.That(saying).IsEquivalentTo(returning);
    }

    /// <summary>
    /// Refused rather than one picked: whichever was dropped, the poll would not be the one asked
    /// for. Refused before the tray is asked, so no tools are needed behind it.
    /// </summary>
    [Test]
    public async Task RefreshTakesAConnectionOrABuildNotBoth()
    {
        var tools = new BuildTools(new(null!));
        var exception = await Assert.That(async () => await tools.Refresh("gh", "gh/Verify/test.yml/main")).Throws<McpException>();
        await Assert.That(exception!.Message).IsEqualTo("Pass connectionId or key, not both.");
    }

    [Test]
    public async Task EveryToolIsDescribed()
    {
        await Assert.That(methods.All(_ => _.GetCustomAttribute<DescriptionAttribute>() is not null)).IsTrue();
        await Assert.That(methods.Length).IsEqualTo(19);
    }
}
