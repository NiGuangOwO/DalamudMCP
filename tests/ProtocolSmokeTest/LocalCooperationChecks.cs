using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DalamudMCP.Mcp;
using Newtonsoft.Json.Linq;

namespace ProtocolSmokeTest;

internal static class LocalCooperationChecks
{
    private const string Token = "cooperation-test-token";
    private const string FirstCharacter = "18446744073709551610";
    private const string SecondCharacter = "18446744073709551611";

    public static async Task RunAsync(Action<string, bool> check)
    {
        var directory = Directory.CreateTempSubdirectory("dalamud-cooperation-");
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var game = new FakeGame(FirstCharacter, SecondCharacter);
            var registry = game.Registry();
            LocalCooperation.Register(registry, () => Token, deadline.Token, directory.FullName);
            using var server = Start(registry, 0);
            using var registration = LocalClientRegistration.Publish(server.Port, server.LocalInstanceId, directory.FullName);
            using var child = StartPeer(server.Port, directory.FullName);
            try
            {
                var peerPort = await child.StandardOutput.ReadLineAsync(deadline.Token);
                check("a second process with the same configured port gets its own port", int.TryParse(peerPort, out var port) && port != server.Port);

                var advertised = LocalClientRegistration.Read(directory.FullName).ToArray();
                var first = advertised.Single(a => a.ProcessId == Environment.ProcessId);
                var second = advertised.Single(a => a.ProcessId == child.Id);
                await using var client = new LocalMcpPeer(first);
                await client.Connect(Token, deadline.Token);
                Task<JObject> List() => client.Call("list_local_clients", new JObject(), deadline.Token);
                Task<JObject> Move(JObject args) => client.Call("move_local_clients_and_wait", args, deadline.Token);

                var visible = (await List())["clients"]!.OfType<JObject>().ToArray();
                check("discovery verifies two distinct real loopback sessions and exact 64-bit character IDs", visible.Length == 2 &&
                    visible.All(item => item.Value<string>("status") == "ready") &&
                    visible.Select(item => item.Value<string>("contentId")).ToHashSet().SetEquals([FirstCharacter, SecondCharacter]));
                var page = await client.Call("list_local_clients", new JObject { ["limit"] = 1 }, deadline.Token);
                var tail = await client.Call("list_local_clients", new JObject { ["limit"] = 1, ["offset"] = page["nextOffset"]!.DeepClone() }, deadline.Token);
                check("local discovery resumes at the next offset", page["clients"]!.Count() == 1 && tail["clients"]!.Count() == 1 &&
                    tail["nextOffset"]!.Type == JTokenType.Null && page["clients"]![0]!.Value<int>("processId") != tail["clients"]![0]!.Value<int>("processId"));

                var stale = first with { InstanceId = Guid.NewGuid() };
                await using (var wrongListener = new LocalMcpPeer(stale))
                {
                    var rejected = false;
                    try { await wrongListener.Connect(Token, deadline.Token); }
                    catch (ToolException) { rejected = true; }
                    check("a stale identity at a still-live port is refused", rejected);
                }

                var move = new JObject
                {
                    ["targets"] = new JArray(Target(first, FirstCharacter), Target(second, SecondCharacter)),
                    ["expectedTerritoryId"] = 55, ["expectedWorldId"] = 44, ["expectedInstance"] = 0,
                };
                var preview = await Move(move);
                check("cooperation defaults to paired dry-run and submits no movement", preview.Value<string>("status") == "dry_run" &&
                    preview.Value<bool>("outcomeVerified") == false && game.Movements == 0);

                var wrong = (JObject)move.DeepClone();
                wrong["dryRun"] = false;
                wrong["targets"]![1]!["contentId"] = "13";
                var refused = await Move(wrong);
                check("a missing party member or mismatched identity prevents every dispatch", refused.Value<string>("status") == "preflight_failed" && game.Movements == 0);

                move["dryRun"] = false;
                var arrived = await Move(move);
                check("paired movement requires both verified arrivals and forwards fresh character, party and zone guards", arrived.Value<string>("status") == "arrived" &&
                    arrived.Value<bool>("outcomeVerified") && game.Movements == 1 &&
                    arrived["participants"]!.OfType<JObject>().All(item => item["movement"]!.Value<int>("attempts") == 1 &&
                        item["finalCheck"]!.Value<bool>("inRange")));

                move["targets"]![1]!["position"]!["x"] = -1;
                var split = await Move(move);
                check("a client no longer in range at the final check is reported incomplete without replaying travel",
                    split.Value<string>("status") == "incomplete" && !split.Value<bool>("outcomeVerified") && game.Movements == 2 &&
                    split["participants"]![1]!.Value<string>("status") == "not_verified" &&
                    split["participants"]![1]!["movement"]!.Value<int>("attempts") == 2);

                await child.StandardInput.WriteLineAsync("close");
                await child.WaitForExitAsync(deadline.Token);
                var remaining = (await List())["clients"]!.OfType<JObject>().ToArray();
                check("stopped clients disappear while the first remains usable", remaining.Length == 1 && remaining[0].Value<int>("processId") == Environment.ProcessId);
            }
            finally
            {
                if (!child.HasExited)
                {
                    await child.StandardInput.WriteLineAsync("close");
                    using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try { await child.WaitForExitAsync(shutdown.Token); }
                    catch (OperationCanceledException) { child.Kill(); await child.WaitForExitAsync(); }
                }
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    public static async Task<int> RunPeer(int port, string directory)
    {
        using var server = Start(new FakeGame(SecondCharacter, FirstCharacter).Registry(), port);
        using var registration = LocalClientRegistration.Publish(server.Port, server.LocalInstanceId, directory);
        Console.WriteLine(server.Port);
        await Console.In.ReadLineAsync();
        return 0;
    }

    private static McpServer Start(ToolRegistry registry, int port)
    {
        var server = new McpServer(registry, new InlineGameThread(), _ => { }) { TokenProvider = () => Token };
        server.Start(port, useAvailablePortOnConflict: true);
        return server;
    }

    private static Process StartPeer(int port, string directory)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true, CreateNoWindow = true,
        };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(LocalCooperationChecks).Assembly.Location);
        foreach (var arg in new[] { "--local-cooperation-peer", port.ToString(), directory }) info.ArgumentList.Add(arg);
        return Process.Start(info)!;
    }

    private static JObject Target(LocalClientAddress address, string contentId) => new()
    {
        ["instanceId"] = address.InstanceId.ToString("N"), ["contentId"] = contentId,
        ["position"] = new JObject { ["x"] = 5, ["y"] = 0, ["z"] = 7 },
    };

    private sealed class InlineGameThread : IGameThread
    {
        public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(func());
    }

    private sealed class FakeGame(string contentId, string partyMember)
    {
        public int Movements { get; private set; }

        public ToolRegistry Registry()
        {
            var registry = new ToolRegistry { AllowMutating = () => true };
            registry.Add("get_client_state", "Client", "Fake client state", Json.Schema(), _ => new JObject
            {
                ["processId"] = Environment.ProcessId, ["loggedIn"] = true, ["territoryType"] = 55, ["instance"] = 0,
            });
            registry.Add("get_local_player", "Player", "Fake player state", Json.Schema(), _ => new JObject
            {
                ["playerLoaded"] = true, ["contentId"] = contentId, ["currentWorldId"] = 44,
            });
            registry.Add("get_party", "Party", "Fake party state", Json.Schema(), _ => new JObject
            {
                ["complete"] = true, ["available"] = true, ["members"] = new JArray(new JObject { ["contentId"] = partyMember }),
            });
            registry.AddAsync("move_and_wait", "Move", "Fake movement", Json.Schema(), args =>
            {
                if (args.Value<string>("expectedContentId") != contentId || args.Value<int?>("expectedTerritoryId") != 55 ||
                    args.Value<int?>("expectedInstance") != 0 || args.Value<int?>("expectedWorldId") != 44 ||
                    args["expectedPartyContentIds"]?[0]?.Value<string>() != partyMember)
                    throw new ToolException("missing participant guards");
                if (args.Value<bool>("dryRun")) return Task.FromResult<object?>(new JObject
                {
                    ["status"] = "dry_run", ["inRange"] = Movements > 0 && args["position"]!.Value<int>("x") >= 0,
                });
                return Task.FromResult<object?>(new JObject { ["status"] = "arrived", ["outcomeVerified"] = true, ["attempts"] = ++Movements });
            }, mutating: true);
            return registry;
        }
    }
}
