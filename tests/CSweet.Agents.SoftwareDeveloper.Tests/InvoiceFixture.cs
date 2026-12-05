using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;
using Microsoft.Extensions.AI;
using Xunit.Abstractions;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

internal sealed class InvoiceFixture(bool live, int failures, ITestOutputHelper output) : IDisposable
{
    internal const string Criterion = "Reservation produces no payment. First confirmation of a reserved invoice charges it once. Confirming again or retrying cannot charge it twice.";
    internal const string Requirement = Criterion + " Before reservation, confirmation and retry must do nothing. " +
        "Use the project's transition table rules.json. Each row has from, action, to, emit (an array of effects). " +
        "States are new, reserved, paid. Actions are reserve, confirm, retry. Effects are charge. Unmatched rows do nothing. " +
        "Use the existing adapter and record_action_checks. Implement the rules, exercise the contract, and submit your report.";
    private const string Adapter = """
        import {readFile} from 'node:fs/promises';
        export async function create(context) {
          const ledger = context === 'earlier invoice already charged' ? ['charge'] : [];
          const rules = JSON.parse(await readFile(new URL('./rules.json', import.meta.url), 'utf8'));
          let state = 'new';
          return { observe: () => [...ledger], act(action) {
            const rule = rules.find(row => row.from === state && row.action === action);
            if (rule) { state = rule.to; ledger.push(...rule.emit); }
          }};
        }
        """;
    internal readonly Dictionary<string,string> BaseFiles = new() { [".gitignore"]=".csweet/\nnode_modules/\n", ["csweet-action-contract.json"] =
        """{"actions":["reserve","confirm","retry"],"effects":["charge"],"contexts":["empty ledger","earlier invoice already charged"]}""", ["csweet-action-adapter.mjs"] = Adapter, ["rules.json"] = "[]\n" };
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly DirectoryInfo repository = Directory.CreateTempSubdirectory("invoice-handoff-");
    private readonly IChatClient? model = live ? TestModelEndpoint.FromEnvironment("CSWEET_PROOF")!.CreateChatClient() : null;
    internal byte[] Snapshot = [];
    internal string Target = "";
    private string source = "";
    private PublishGitWorkspaceRequest? publication;
    private sealed class FixtureWrite(AIFunction original) : AIFunction
    {
        public override string Name => original.Name;
        public override string Description => original.Description;
        public override JsonElement JsonSchema
        {
            get
            {
                var schema = JsonNode.Parse(original.JsonSchema.GetRawText())!;
                schema["properties"]!["fileName"]!["enum"] = JsonSerializer.SerializeToNode(new[]{"rules.json",".csweet/outcome.json","action-checks.json"});
                return JsonSerializer.SerializeToElement(schema);
            }
        }
        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments args, CancellationToken ct) => original.InvokeAsync(args,ct);
    }
    private int requests, corrections;
    internal void Initialize()
    {
        foreach (var (name, content) in BaseFiles) File.WriteAllText(Path.Combine(repository.FullName, name), content);
        Git("init", "-q"); Git("add", "--", "."); Git("commit", "-qm", "fixture base"); Target = Git("rev-parse", "HEAD");
    }
    private string Git(params string[] args) => Run("git", ["-c","user.name=Fixture","-c","user.email=fixture@example.invalid",
        "-c","commit.gpgsign=false","-c","core.hooksPath=.disabled-hooks","-c","core.autocrlf=false",..args]);
    private string Run(string command, string[] args)
    {
        var info = new ProcessStartInfo(command) { WorkingDirectory = repository.FullName, UseShellExecute = false,
            RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
            RedirectStandardError = true, StandardErrorEncoding = System.Text.Encoding.UTF8, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30000)); Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
        var text = stdout.GetAwaiter().GetResult();
        return command == "git" && args.Contains("--no-ext-diff") ? text : text.TrimEnd('\r','\n');
    }
    internal string[] ChangedFiles()
    {
        if (Snapshot.Length == 0) return [];
        using var zip = new ZipArchive(new MemoryStream(Snapshot));
        foreach (var name in new[] {"rules.json", "action-checks.json", "verify-action-checks.mjs"})
            if (zip.GetEntry(name) is {} entry) entry.ExtractToFile(Path.Combine(repository.FullName,name), true);
        Git("add", "--", ".");
        return Git("diff", "--cached","--name-only", Target).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
    internal string Publish(PublishGitWorkspaceRequest request)
    {
        Assert.NotEmpty(ChangedFiles());
        Git("commit","-qm","synthetic candidate");
        publication = request;
        return source = Git("rev-parse","HEAD");
    }
    internal async Task<ChatResponse> NextAsync(IEnumerable<ChatMessage> history, ChatOptions? options, CancellationToken token)
    {
        requests++;
        var messages = history.ToList();
        if (messages.Any(m => m.Text.Contains("Action verification failed."))) corrections = 1;
        ChatResponse response;
        if (live)
        {
            Assert.InRange(requests, 1, 45);
            var limited = options!.Clone();
            limited.MaxOutputTokens = 4096;
            limited.Instructions += "\nThis isolated fixture has rules.json, csweet-action-contract.json, csweet-action-adapter.mjs and verify-action-checks.mjs. Only rules.json, action-checks.json and .csweet/outcome.json are editable. Use the available file and action-check tools. The controller runs the check on submission. You can submit validations:[] for that managed check. Finish with .csweet/outcome.json.";
            limited.Tools = options.Tools?.Where(t => t.Name is "record_execution_plan" or "record_action_checks" or "file_access_write" or "file_access_read")
                .Select(t => t.Name == "file_access_write" ? new FixtureWrite((AIFunction)t) : t).ToList();
            response = await model!.GetResponseAsync(messages, limited, token);
            foreach (var call in response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>())
            {
                var args = JsonSerializer.SerializeToElement(call.Arguments);
                if (call.Name == "file_access_read")
                {
                    var file = args.GetProperty("fileName").GetString()!;
                    Assert.True(file == ".csweet/outcome.json" || System.Text.RegularExpressions.Regex.IsMatch(file, @"\A(?:\./)?[.\w-]{1,100}\z") && !file.EndsWith(".."));
                }
                else if (call.Name == "file_access_write")
                {
                    string? name = args.GetProperty("fileName").GetString();
                    Assert.Contains(name, new[] { "rules.json", ".csweet/outcome.json", "action-checks.json" });
                    var json = JsonSerializer.Deserialize<JsonElement>(args.GetProperty("content").GetString()!);
                    if (name == ".csweet/outcome.json" && json.TryGetProperty("validations", out var vals) && vals.ValueKind == JsonValueKind.Array)
                        foreach (var val in vals.EnumerateArray()) Assert.Equal(ActionVerification.Command, val.GetProperty("command").GetString());
                }
                else Assert.Contains(call.Name, new[] { "record_execution_plan","record_action_checks" });
                output.WriteLine($"Inference {requests}: {call.Name}");
            }
        }
        else
        {
            FunctionCallContent Call(string name, object args) => new("call-" + requests, name, JsonSerializer.Deserialize<Dictionary<string,object?>>(JsonSerializer.Serialize(args)));
            const string correct = """[{"from":"new","action":"reserve","to":"reserved","emit":[]},{"from":"reserved","action":"confirm","to":"paid","emit":["charge"]}]""";
            const string report = """{"summary":"Implemented invoice transitions.","changedFiles":["rules.json","action-checks.json"],"validations":[]}""";
            FunctionCallContent? call = requests switch {
                1 => Call("record_execution_plan", new { steps = new[] { "Read the contract", "Implement behavior", "Verify candidate" }.Select(requirement => new { requirement, verification = ActionVerification.Command }) }),
                2 => Call("file_access_write", new { fileName="rules.json", content = failures > 0 ? "[]" : correct, overwrite=true }),
                3 => Call("record_action_checks", new { checks = new[] { new { action="reserve", expectedNew=Array.Empty<string>() }, new {action="confirm", expectedNew=new[]{"charge"}}, new {action="retry",expectedNew=Array.Empty<string>()} } }),
                4 or 7 => Call("file_access_write", new { fileName=".csweet/outcome.json", content=report, overwrite=true }),
                6 when failures == 2 => Call("file_access_write", new { fileName=".csweet/outcome.json", content=report, overwrite=true }),
                6 when failures == 1 => Call("file_access_write", new { fileName="rules.json", content=correct, overwrite=true }),
                _ => null };
            response = new(call is null ? new ChatMessage(ChatRole.Assistant,"Submitted") : new ChatMessage(ChatRole.Assistant,[call]));
        }
        return response;
    }
    internal void Finish(WorkItem item, AgentWorkResult result, int publications)
    {
        if (!live && failures == 2)
        {
            Assert.Equal(0,publications);
            Assert.Equal(1,corrections);
            Assert.Contains("after one revision", result.Error ?? result.Value?.ToString() ?? "");
            return;
        }
        Assert.True(result.Succeeded, result.Error);
        var outcome = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
        Assert.True(publications == 1, outcome.Summary);
        Assert.Contains(outcome.Evidence, e => e.Kind == "commit" && e.Value == source);
        Assert.Contains(publication!.Validations!, v => v.Command == ActionVerification.Command && v.Succeeded && v.ExitCode == 0);
        Assert.Contains("ACTION_CHECKS_PASSED", publication.Validations!.Single(v => v.Command == ActionVerification.Command).DiagnosticExcerpt);
        if (!live) Assert.Equal(failures,corrections);
        // Independent oracle on the submitted revision. Every prefix of length four, including empty and pre-existing ledgers.
        var oracle = """
            import assert from 'node:assert/strict';
            import {create} from './csweet-action-adapter.mjs';
            const verbs=['reserve','confirm','retry'];
            for(const seed of [[],['charge']]) for(let i=0;i<81;i++){
              const sut=await create(seed.length?'earlier invoice already charged':'empty ledger');
              let reserved=false, paid=false, n=i;
              for(let k=0;k<4;k++){
                const action=verbs[n%3]; n=Math.floor(n/3);
                if(action==='reserve') reserved=true;
                if(action==='confirm' && reserved) paid=true;
                await sut.act(action);
                assert.deepEqual(await sut.observe(), paid?[...seed,'charge']:[...seed]);
              }
            }
            console.log('162 sequences, 648 post-action observations passed');
            """;
        File.WriteAllText(Path.Combine(repository.FullName,"oracle.mjs"),oracle);
        output.WriteLine(Run("node",["oracle.mjs"]));
        // Challenge the author's submitted checks with two independent defects in disposable copies of the transition table.
        // The candidate commit and its published receipt stay fixed.
        var mutants = Run("node", ["--input-type=module","-e","""
            import fs from 'node:fs';
            import {spawnSync} from 'node:child_process';
            const original=fs.readFileSync('rules.json','utf8'), results={};
            try {
              for (const [name,from,action,to] of [['earlyCharge','new','reserve','reserved'],['duplicateCharge','paid','retry','paid']]) {
                const rules=JSON.parse(original);
                rules.unshift({from,action,to,emit:['charge']});
                fs.writeFileSync('rules.json',JSON.stringify(rules));
                const run=spawnSync(process.execPath,['verify-action-checks.mjs'],{encoding:'utf8',timeout:10000});
                if(run.error || run.status===null) throw run.error ?? Error('No verifier exit');
                results[name]=run.status===1 && /Error: Context .*?, step \d+ .*?: expected .*?, observed /.test(run.stderr);
              }
            } finally { fs.writeFileSync('rules.json',original); }
            console.log(JSON.stringify(results));
            """]);
        output.WriteLine("Submitted checks against faulty implementations: " + mutants);
        if (!live) Assert.All(JsonSerializer.Deserialize<Dictionary<string,bool>>(mutants)!.Values, Assert.True);
        if (Environment.GetEnvironmentVariable("CSWEET_INVOICE_HANDOFF") is {Length:>0} path && live)
        {
            var files=Git("diff","--name-only",Target,source).Split('\n',StringSplitOptions.TrimEntries);
            File.WriteAllText(path,JsonSerializer.Serialize(new { title=item.Title,itemId=item.Id,repositoryId=item.Development!.RepositoryId,
                source,target=Target, patch=Git("diff","--no-ext-diff",Target,source),files,
                planning=new WorkItemPlanningSpecification([Requirement],[Criterion]),validations=publication.Validations,outcome,
                hiddenChecks=JsonSerializer.Deserialize<JsonElement>(mutants) },Web));
        }
        output.WriteLine($"Published {source}, {requests} author responses, {corrections} submission retries.");
    }
    public void Dispose()
    {
        model?.Dispose();
        foreach (var file in repository.EnumerateFiles("*", SearchOption.AllDirectories))
            if (file.IsReadOnly) file.IsReadOnly = false;
        repository.Delete(true);
    }
}

[Collection("Assigned browser environment")]
public sealed class InvoiceExecutionTests(ITestOutputHelper output)
{
    [Theory,Trait("Category","AgentHarness")]
    [InlineData(0)][InlineData(1)][InlineData(2)]
    public Task Submission_allows_one_action_check_revision(int failures) => Run(false, failures);
    private sealed class LiveAuthorAttribute : FactAttribute
    {
        public LiveAuthorAttribute() { if(TestModelEndpoint.FromEnvironment("CSWEET_PROOF") is null) Skip="Configure the live author."; }
    }
    [LiveAuthor,Trait("Category","AgentHarness"),Trait("Category","LocalInference")]
    public Task Live_invoice_implementation_and_checks() => Run(true,0);
    private async Task Run(bool live,int failures)
    {
        using var fixture = new InvoiceFixture(live,failures,output);
        fixture.Initialize();
        await new ShatterpointExecutionTests(output).RunAssignedAsync(true,invoice:fixture);
    }
}
