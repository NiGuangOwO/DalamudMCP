using System.Reflection;
using System.Runtime.Loader;
using DalamudMCP.Mcp;
using DalamudMCP.Tools;
using Newtonsoft.Json.Linq;

var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
var sdkCandidates = new[] {
    Environment.GetEnvironmentVariable("DALAMUD_HOME"),
    Path.Combine(appData, "XIVLauncherCN", "addon", "Hooks", "dev"),
    Path.Combine(appData, "XIVLauncher", "addon", "Hooks", "dev"),
}.Where(d => !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "Dalamud.dll")))
 .Select(d => Path.GetFullPath(d!))
 .Distinct(StringComparer.OrdinalIgnoreCase)
 .ToArray();
var sdkPath = sdkCandidates[0];
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    var candidate = Path.Combine(sdkPath, new AssemblyName(e.Name).Name + ".dll");
    return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
};
await Tests.Run(Assembly.LoadFrom(Path.Combine(sdkPath, "Dalamud.dll")), sdkCandidates);

internal static class Tests
{
    private static int checks;
    private const string Url = "https://example.test/index.json";
    private static void Check(bool ok, string label)
    { if (!ok) throw new Exception("FAIL " + label); checks++; Console.WriteLine("PASS " + label); }
    private static async Task Reject(Func<Task> action, string label)
    {
        try { await action(); }
        catch (ToolException) { Check(true, label); return; }
        throw new Exception("FAIL expected refusal: " + label);
    }
    private static Task<object?> Call(ToolRegistry registry, string name, JObject? args = null)
    {
        var tool = registry.Find(name)!;
        return tool.AsyncHandler is null ? Task.FromResult(tool.Handler!(args ?? new JObject())) : tool.AsyncHandler(args ?? new JObject());
    }
    private static async Task<JObject> Finish(PluginInstallerTools tools)
    {
        for (var i = 0; i < 500; i++)
        {
            var op = tools.Operation(null);
            if (op.Value<bool>("terminal")) return op;
            await Task.Delay(5);
        }
        throw new Exception("operation did not finish");
    }

    private static void ValidateOtherSdkShapes(string[] sdkCandidates)
    {
        // Validate every installed SDK (e.g. both CN and Global on developer machines).
        // Skip the primary SDK already validated in the default ALC to avoid duplicate loads.
        foreach (var dir in sdkCandidates.Skip(1))
        {
            var alc = new AssemblyLoadContext("SdkShape-" + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(dir)))), isCollectible: true);
            alc.Resolving += (ctx, name) =>
            {
                var candidate = Path.Combine(dir, name.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };
            try
            {
                var otherSdk = alc.LoadFromAssemblyPath(Path.Combine(dir, "Dalamud.dll"));
                DalamudInstallerBackend.ValidateShape(otherSdk);
                DalamudInstallerBackend.ValidateDisableShape(otherSdk);
                Check(true, "secondary installed SDK shape validated: " + dir);
            }
            finally
            {
                alc.Unload();
            }
        }
    }

    internal static async Task Run(Assembly sdk, string[] sdkCandidates)
    {
        DalamudInstallerBackend.ValidateShape(sdk);
        DalamudInstallerBackend.ValidateDisableShape(sdk);
        Check(true, "all reflected installer signatures match the installed SDK");
        ValidateOtherSdkShapes(sdkCandidates);
        var unavailable = new DalamudInstallerBackend(new DalamudMCP.GameServices());
        await Reject(() => { unavailable.Repositories(); return Task.CompletedTask; }, "unavailable SDK services refuse without blocking the framework");
        var gate = false;
        var fake = new BlockingBackend();
        var registry = new ToolRegistry { AllowMutating = () => gate };
        using var tools = new PluginInstallerTools(registry, fake, () => gate);
        Check(registry.Tools.Count == 2 && registry.Visible().Count() == 1, "mutation tool hidden with gate disabled; read tool available");
        await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "refresh_repositories" }), "direct handler also checks mutation gate");
        await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "disable", ["internalName"] = "Probe", ["expectedVersion"] = "1.2.3.4" }),
            "repository disable also checks the mutation gate");
        gate = true;
        foreach (var url in new[] { "file:///tmp/index", "https://user:pass@example.test/x", "https://example.test/x#fragment", " https://example.test/x", "relative", "ftp://example.test/x" })
            await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "add_repository", ["url"] = url }), "invalid URL rejected: " + url);
        foreach (var value in new JToken[] { "true", 1, JValue.CreateNull() })
            await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "set_repository_enabled", ["url"] = Url, ["enabled"] = value }), "enabled requires a JSON boolean");
        await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "uninstall", ["internalName"] = "DalamudMCP", ["expectedVersion"] = "1.0.0.33" }), "MCP self uninstall refused before execution");
        await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "install", ["internalName"] = "Probe", ["repositoryUrl"] = Url }), "install requires observed version");
        await Reject(() => Call(registry, "plugin_installer_query", JObject.Parse("{\"action\":\"repositories\",\"cursor\":99999999999999999999999999999}")), "oversized integer rejected safely");
        Check(PluginInstallerTools.SameUrl("HTTPS://EXAMPLE.TEST:443/index.json", Url), "host and default port normalized");
        Check(!PluginInstallerTools.SameUrl("https://example.test/Index.json", Url), "URL path case preserved");
        var first = (JObject)(await Call(registry, "plugin_installer_manage", new JObject { ["action"] = "refresh_repositories" }))!;
        Check(first.Value<string>("status") == "running", "operation returns before underlying task completes");
        await fake.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "refresh_repositories" }), "second operation rejected while first task still runs");
        gate = false;
        Check(((JObject)(await Call(registry, "plugin_installer_query", new JObject { ["action"] = "operation" }))!).Value<string>("status") == "running", "polling still available when mutation gate closes");
        fake.Release.SetResult();
        Check((await Finish(tools)).Value<string>("status") == "failed", "gate closure prevents subsequent backend mutation");
        gate = true;

        var config = new Configuration();
        var manager = new Manager();
        var dispatches = 0;
        var inDispatch = false;
        var backend = new DalamudInstallerBackend(sdk, manager, config, action =>
        {
            dispatches++; inDispatch = true;
            try { return Task.FromResult(action()); } finally { inDispatch = false; }
        });
        manager.AssertThread = () => Check(inDispatch, "mutation starts on framework dispatch");
        Action allow = () => { };
        var result = await backend.Execute("add_repository", new JObject { ["url"] = Url, ["enabled"] = true }, allow);
        Check(config.ThirdRepoList.Count == 1 && config.SaveCount == 1 && manager.RefreshCount == 1 && result.Value<bool>("stateVerified"), "add saves and refreshes exact repository");
        // Refresh fixture mirrors configured state, as the real manager does.
        manager.Config = config;
        await Reject(() => backend.Execute("add_repository", new JObject { ["url"] = Url, ["enabled"] = false }, allow), "duplicate repository refused without replacing its state");
        await backend.Execute("set_repository_enabled", new JObject { ["url"] = Url, ["enabled"] = false }, allow);
        Check(!Configuration.Enabled(config.ThirdRepoList[0]) && !backend.Repositories().Single(r => r.Value<string>("url") == Url).Value<bool>("effectiveEnabled"), "disable updates both configuration and runtime");
        await backend.Execute("set_repository_enabled", new JObject { ["url"] = Url, ["enabled"] = true }, allow);
        Check(Configuration.Enabled(config.ThirdRepoList[0]), "enable restores configured repository");
        await Reject(() => backend.Execute("remove_repository", new JObject { ["url"] = manager.MainRepo.PluginMasterUrl }, allow), "main repository protected");
        config.AddPresetThirdRepos = true;
        await Reject(() => backend.Execute("add_repository", new JObject { ["url"] = Repo.PresetRepos.First(), ["enabled"] = false }, allow), "automatic preset protected rather than falsely disabled");
        config.AddPresetThirdRepos = false;

        var manifest = new Remote { InternalName = "Probe", SourceRepo = manager.Repos.Single(r => r.PluginMasterUrl == Url) };
        manager.AvailablePlugins.Add(manifest);
        var install = new JObject { ["internalName"] = "Probe", ["repositoryUrl"] = Url, ["expectedVersion"] = "1.2.3.4", ["testing"] = false };
        var stale = (JObject)install.DeepClone(); stale["expectedVersion"] = "9.0";
        await Reject(() => backend.Execute("install", stale, allow), "stale version refused before installer invocation");
        manager.SafeMode = true;
        await Reject(() => backend.Execute("install", install, allow), "safe mode refused"); manager.SafeMode = false;
        manifest.DalamudApiLevel = 14;
        await Reject(() => backend.Execute("install", install, allow), "API mismatch refused"); manifest.DalamudApiLevel = 15;
        manifest.SourceRepo.State = "Fail";
        await Reject(() => backend.Execute("install", install, allow), "failed repository refused"); manifest.SourceRepo.State = "Success";
        result = await backend.Execute("install", install, allow);
        Check(result.Value<bool>("installed") && result.Value<bool>("isLoaded") && manager.InstallCount == 1, "install verifies resulting identity, version, source and loaded state");
        await Reject(() => backend.Execute("install", install, allow), "existing installation never overwritten");
        var uninstall = new JObject { ["internalName"] = "Probe", ["expectedVersion"] = "1.2.3.4" };
        var local = manager.InstalledPlugins.Single();
        local.IsDev = true;
        await Reject(() => backend.Execute("uninstall", uninstall, allow), "development plugin uninstall refused"); local.IsDev = false;
        local.State = "Loading";
        await Reject(() => backend.Execute("uninstall", uninstall, allow), "lifecycle transition refused"); local.State = "Loaded";
        local.FailUnload = true;
        await Reject(() => backend.Execute("uninstall", uninstall, allow), "unload failure propagated");
        Check(!local.Manifest.ScheduledForDeletion && manager.InstalledPlugins.Count == 1, "unload failure never schedules or removes plugin");
        local.FailUnload = false;
        result = await backend.Execute("uninstall", uninstall, allow);
        Check(result.Value<bool>("removedFromManager") && result.Value<bool>("deletionScheduled") && !result.Value<bool>("filesDeleted") && result.Value<bool>("configurationPreserved"), "uninstall distinguishes scheduled file deletion and preserves configuration");
        Check(manager.InstalledPlugins.Count == 0 && local.Trace.SequenceEqual(new[] { "unload-failed", "unload", "schedule", "remove" }), "verified unload precedes schedule and manager removal");
        var online = new Local();
        var sameNameDeveloper = new Local { IsDev = true };
        manager.InstalledPlugins.AddRange(new[] { online, sameNameDeveloper });
        var profiles = new FakeProfiles();
        var extraProfile = new Profile { IsEnabled = false };
        profiles.ProfilesList.Add(extraProfile);
        foreach (var profile in profiles.ProfilesList) profile.States[online.EffectiveWorkingPluginId] = true;
        var unrelatedId = Guid.NewGuid(); profiles.DefaultProfile.States[unrelatedId] = true;
        online.Wanted = () => profiles.ProfilesList.Any(p => p.IsEnabled && p.WantsPlugin(online.EffectiveWorkingPluginId) is true);
        var disableBackend = new DalamudInstallerBackend(sdk, manager, config, action => Task.FromResult(action()), profiles);
        profiles.IsBusy = true;
        await Reject(() => disableBackend.Execute("disable", uninstall, allow), "repository disable refuses a busy profile manager");
        profiles.IsBusy = false;
        var wrongVersion = (JObject)uninstall.DeepClone(); wrongVersion["expectedVersion"] = "9.0.0.0";
        await Reject(() => disableBackend.Execute("disable", wrongVersion, allow), "repository disable refuses stale versions before changing profiles");
        online.State = "Loading";
        await Reject(() => disableBackend.Execute("disable", uninstall, allow), "repository disable refuses lifecycle transitions"); online.State = "Loaded";
        manager.InstalledPlugins.Add(new Local());
        await Reject(() => disableBackend.Execute("disable", uninstall, allow), "repository disable refuses duplicate online identities even when one developer copy exists");
        manager.InstalledPlugins.RemoveAt(manager.InstalledPlugins.Count - 1);
        online.FailUnload = true;
        await Reject(() => disableBackend.Execute("disable", uninstall, allow), "repository disable propagates unload failure after profile changes");
        Check(online.IsLoaded && manager.InstalledPlugins.Count == 2 && !online.Manifest.ScheduledForDeletion,
            "failed repository disable keeps both installations and never schedules deletion");
        online.FailUnload = false;
        result = await disableBackend.Execute("disable", uninstall, allow);
        Check(result.Value<bool>("stateVerified") && result.Value<bool>("installed") && !result.Value<bool>("enabled") && !online.IsLoaded && !online.IsWantedByAnyProfile,
            "repository disable confirms both profile-disabled and unloaded online state");
        Check(sameNameDeveloper.IsLoaded && sameNameDeveloper.Trace.Count == 0 && manager.InstalledPlugins.Count == 2,
            "exact online selection preserves the same-name developer instance");
        Check(profiles.ProfilesList.All(p => p.WantsPlugin(online.EffectiveWorkingPluginId) is false && p.ApplyCalls == 0) &&
            profiles.DefaultProfile.WantsPlugin(unrelatedId) is true && !online.Manifest.ScheduledForDeletion,
            "disable updates only the selected GUID across declaring profiles without reconciling other plugins or deleting files");
        var oldUnloads = online.Trace.Count;
        await disableBackend.Execute("disable", uninstall, allow);
        Check(online.Trace.Count == oldUnloads, "already disabled repository plugin is not unloaded twice");
        await backend.Execute("remove_repository", new JObject { ["url"] = Url }, allow);
        Check(config.ThirdRepoList.Count == 0, "remove deletes only selected repository entry");
        Check(dispatches > 10, "asynchronous phases return through framework dispatcher");

        // —— Global Dalamud model: MainRepo + IsThirdParty + ThirdRepoList; no AddPresetThirdRepos/LastSuccessfulRefresh/PresetRepos ——
        var globalConfig = new GlobalConfiguration();
        var globalManager = new GlobalManager { Config = globalConfig };
        var globalBackend = new DalamudInstallerBackend(sdk, globalManager, globalConfig, action => Task.FromResult(action()));
        var globalRows = globalBackend.Repositories();
        Check(globalRows.Single(r => r.Value<bool>("isMain")).Value<bool>("canManage") is false &&
              globalRows.All(r => r["lastSuccessfulRefresh"]!.Type == JTokenType.Null && r.Value<bool>("isPreset") is false),
            "global model lists main repository as protected without preset or refresh timestamp");
        await Reject(() => globalBackend.Execute("remove_repository", new JObject { ["url"] = globalManager.MainRepo.PluginMasterUrl }, allow),
            "global model protects MainRepo");
        var globalAdd = await globalBackend.Execute("add_repository", new JObject { ["url"] = Url, ["enabled"] = true }, allow);
        Check(globalConfig.ThirdRepoList.Count == 1 && globalConfig.SaveCount == 1 && globalAdd.Value<bool>("stateVerified"),
            "global model adds repository to ThirdRepoList");
        await globalBackend.Execute("set_repository_enabled", new JObject { ["url"] = Url, ["enabled"] = false }, allow);
        Check(!globalBackend.Repositories().Single(r => r.Value<string>("url") == Url).Value<bool>("effectiveEnabled"),
            "global model disables repository");
        var mainManifest = new GlobalRemote { InternalName = "OfficialProbe", SourceRepo = globalManager.MainRepo };
        globalManager.AvailablePlugins.Add(mainManifest);
        var officialInstall = await globalBackend.Execute("install", new JObject {
            ["internalName"] = "OfficialProbe", ["repositoryUrl"] = globalManager.MainRepo.PluginMasterUrl, ["expectedVersion"] = "1.2.3.4", ["testing"] = false
        }, allow);
        Check(officialInstall.Value<bool>("installed") && officialInstall.Value<bool>("stateVerified"),
            "global model verifies OFFICIAL origin for MainRepo installs");
        await globalBackend.Execute("remove_repository", new JObject { ["url"] = Url }, allow);
        Check(globalConfig.ThirdRepoList.Count == 0, "global model removes repository from ThirdRepoList");

        // —— CN unified RepoList model: RepoList + LastSuccessfulRefresh + IReadOnlyList<string> PresetRepos; no MainRepo/IsThirdParty/AddPresetThirdRepos ——
        var cnConfig = new CnConfiguration();
        var cnManager = new CnManager();
        var cnProfiles = new FakeProfiles();
        var cnBackend = new DalamudInstallerBackend(sdk, cnManager, cnConfig, action => Task.FromResult(action()), cnProfiles);
        var presetUrl = CnRepo.PresetRepos[0];
        cnConfig.RepoList.Add(new CnRepoSetting { Url = presetUrl, IsEnabled = true });
        cnManager.Config = cnConfig;
        await cnManager.SetPluginReposFromConfigAsync(false);
        var presetRow = cnBackend.Repositories().Single(r => r.Value<string>("url") == presetUrl);
        Check(presetRow.Value<bool>("isPreset") && presetRow.Value<bool>("canManage") && !presetRow.Value<bool>("isMain") &&
              presetRow["lastSuccessfulRefresh"]!.Type != JTokenType.Null,
            "CN unified model marks PresetRepos as informational and manageable with refresh timestamp");
        await cnBackend.Execute("set_repository_enabled", new JObject { ["url"] = presetUrl, ["enabled"] = false }, allow);
        Check(!cnBackend.Repositories().Single(r => r.Value<string>("url") == presetUrl).Value<bool>("effectiveEnabled"),
            "CN unified model can toggle a preset repository in RepoList");
        await cnBackend.Execute("add_repository", new JObject { ["url"] = Url, ["enabled"] = true }, allow);
        Check(cnConfig.RepoList.Count == 2 && cnConfig.SaveCount == 2,
            "CN unified model adds repository to RepoList");
        var cnManifest = new CnRemote { InternalName = "CnProbe", SourceRepo = cnManager.Repos.Single(r => r.PluginMasterUrl == Url) };
        cnManager.AvailablePlugins.Add(cnManifest);
        var cnInstall = await cnBackend.Execute("install", new JObject {
            ["internalName"] = "CnProbe", ["repositoryUrl"] = Url, ["expectedVersion"] = "1.2.3.4", ["testing"] = false
        }, allow);
        Check(cnInstall.Value<bool>("installed") && cnInstall.Value<bool>("stateVerified"),
            "CN unified model verifies PluginMasterUrl origin instead of OFFICIAL");
        var cnLocal = cnManager.InstalledPlugins.Single();
        cnProfiles.DefaultProfile.States[cnLocal.EffectiveWorkingPluginId] = true;
        cnLocal.Wanted = () => cnProfiles.DefaultProfile.WantsPlugin(cnLocal.EffectiveWorkingPluginId) is true;
        var cnDisable = await cnBackend.Execute("disable", new JObject { ["internalName"] = "CnProbe", ["expectedVersion"] = "1.2.3.4" }, allow);
        Check(cnDisable.Value<bool>("stateVerified") && !cnLocal.IsLoaded && !cnLocal.IsWantedByAnyProfile,
            "CN unified model disables repository plugin cleanly");
        await cnBackend.Execute("remove_repository", new JObject { ["url"] = Url }, allow);
        Check(cnConfig.RepoList.Count == 1, "CN unified model removes repository from RepoList");

        tools.Dispose();
        await Reject(() => Call(registry, "plugin_installer_manage", new JObject { ["action"] = "refresh_repositories" }), "disposed host refuses new installer operations");
        Console.WriteLine($"{checks} installer checks passed (offline fixtures and installed SDK shapes; no game installation).");
    }
}

internal sealed class BlockingBackend : IPluginInstallerBackend
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public IReadOnlyList<JObject> Repositories() => Array.Empty<JObject>();
    public IReadOnlyList<JObject> Available() => Array.Empty<JObject>();
    public async Task<JObject> Execute(string kind, JObject args, Action check) { Started.SetResult(); await Release.Task; check(); return new JObject(); }
}
internal sealed class Configuration
{
    // Real settings type is instantiated by the bridge.
    public List<object> ThirdRepoList { get; } = new();
    public static bool Enabled(object setting) => (bool)setting.GetType().GetProperty("IsEnabled")!.GetValue(setting)!;
    public static string Url(object setting) => (string)setting.GetType().GetProperty("Url")!.GetValue(setting)!;
    public bool AddPresetThirdRepos { get; set; }
    public bool DoPluginTest { get; set; }
    public int SaveCount { get; private set; }
    public void QueueSave() => SaveCount++;
}
internal sealed class Repo
{
    public static readonly HashSet<string> PresetRepos = new() { "https://preset.test/index.json" };
    public string PluginMasterUrl { get; set; } = "https://official.test/index.json";
    public bool IsThirdParty { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string State { get; set; } = "Success";
    public DateTimeOffset? LastSuccessfulRefresh { get; set; } = DateTimeOffset.UtcNow;
}
internal sealed class Remote
{
    public string InternalName { get; set; } = "Probe";
    public string Name => InternalName;
    public Version AssemblyVersion { get; set; } = new("1.2.3.4");
    public Version? TestingAssemblyVersion { get; set; }
    public int DalamudApiLevel { get; set; } = 15;
    public int? TestingDalamudApiLevel { get; set; }
    public bool IsTestingExclusive { get; set; }
    public required Repo SourceRepo { get; set; }
}
internal sealed class Manifest
{
    public bool ScheduledForDeletion { get; set; }
    public string InstalledFromUrl { get; set; } = "https://example.test/index.json";
}
internal sealed class Local
{
    public string InternalName { get; set; } = "Probe";
    public Version EffectiveVersion { get; set; } = new("1.2.3.4");
    public bool IsDev { get; set; }
    public string State { get; set; } = "Loaded";
    public bool IsLoaded => State == "Loaded";
    public bool HasEverStartedLoad => true;
    public bool FailUnload { get; set; }
    public Guid EffectiveWorkingPluginId { get; } = Guid.NewGuid();
    public Func<bool>? Wanted { get; set; }
    public bool IsWantedByAnyProfile => Wanted?.Invoke() ?? IsLoaded;
    public Manifest Manifest { get; } = new();
    public List<string> Trace { get; } = new();
    public Task UnloadAsync(object mode)
    {
        Trace.Add(FailUnload ? "unload-failed" : "unload");
        if (FailUnload) throw new ToolException("fixture unload failure");
        State = "Unloaded"; return Task.CompletedTask;
    }
    public void ScheduleDeletion(bool enabled) { Trace.Add("schedule"); Manifest.ScheduledForDeletion = enabled; }
}
internal sealed class Profile
{
    public bool IsEnabled { get; set; } = true;
    public Dictionary<Guid, bool> States { get; } = new();
    public int ApplyCalls { get; private set; }
    public bool? WantsPlugin(Guid id) => States.TryGetValue(id, out var value) ? value : null;
    public Task AddOrUpdateAsync(Guid id, string name, bool state, bool apply)
    { States[id] = state; if (apply) ApplyCalls++; return Task.CompletedTask; }
}
internal sealed class FakeProfiles
{
    public Profile DefaultProfile { get; } = new();
    public List<Profile> ProfilesList { get; } = new();
    public IEnumerable<Profile> Profiles => ProfilesList;
    public bool IsBusy { get; set; }
    public FakeProfiles() => ProfilesList.Add(DefaultProfile);
}
internal sealed class Manager
{
    public Configuration? Config { get; set; }
    public Action AssertThread { get; set; } = () => { };
    public Repo MainRepo { get; } = new();
    public List<Repo> Repos { get; }
    public List<Remote> AvailablePlugins { get; } = new();
    public List<Local> InstalledPlugins { get; } = new();
    public bool PluginsReady => true;
    public bool SafeMode { get; set; }
    public static int DalamudApiLevel => 15;
    public int RefreshCount { get; private set; }
    public int InstallCount { get; private set; }
    public Manager() => Repos = new() { MainRepo, new Repo { PluginMasterUrl = "https://example.test/index.json", IsThirdParty = true } };
    public Task SetPluginReposFromConfigAsync(bool notify)
    {
        AssertThread(); RefreshCount++;
        if (Config is not null)
        { Repos.RemoveAll(r => r.IsThirdParty); Repos.AddRange(Config.ThirdRepoList.Where(Configuration.Enabled).Select(s => new Repo { PluginMasterUrl = Configuration.Url(s), IsThirdParty = true })); }
        return Task.CompletedTask;
    }
    public Task<Local> InstallPluginAsync(Remote remote, bool testing, Dalamud.Plugin.PluginLoadReason reason)
    { AssertThread(); InstallCount++; var local = new Local(); InstalledPlugins.Add(local); return Task.FromResult(local); }
    public void RemovePlugin(Local local) { AssertThread(); local.Trace.Add("remove"); InstalledPlugins.Remove(local); }
}

internal sealed class GlobalRepoSetting
{
    public string Url { get; set; } = "";
    public bool IsEnabled { get; set; }
}
internal sealed class GlobalConfiguration
{
    public List<GlobalRepoSetting> ThirdRepoList { get; } = new();
    public bool DoPluginTest { get; set; }
    public int SaveCount { get; private set; }
    public void QueueSave() => SaveCount++;
}
internal sealed class GlobalRepo
{
    public string PluginMasterUrl { get; set; } = "https://kamori.goats.dev/Plugin/PluginMaster";
    public bool IsThirdParty { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string State { get; set; } = "Success";
}
internal sealed class GlobalRemote
{
    public string InternalName { get; set; } = "OfficialProbe";
    public string Name => InternalName;
    public Version AssemblyVersion { get; set; } = new("1.2.3.4");
    public Version? TestingAssemblyVersion { get; set; }
    public int DalamudApiLevel { get; set; } = 15;
    public int? TestingDalamudApiLevel { get; set; }
    public bool IsTestingExclusive { get; set; }
    public required GlobalRepo SourceRepo { get; set; }
}
internal sealed class GlobalManager
{
    public GlobalConfiguration? Config { get; set; }
    public GlobalRepo MainRepo { get; } = new();
    public List<GlobalRepo> Repos { get; }
    public List<GlobalRemote> AvailablePlugins { get; } = new();
    public List<Local> InstalledPlugins { get; } = new();
    public bool PluginsReady => true;
    public bool SafeMode { get; set; }
    public static int DalamudApiLevel => 15;
    public GlobalManager() => Repos = new() { MainRepo };
    public Task SetPluginReposFromConfigAsync(bool notify)
    {
        if (Config is not null)
        {
            Repos.RemoveAll(r => r.IsThirdParty);
            Repos.AddRange(Config.ThirdRepoList.Where(s => s.IsEnabled).Select(s => new GlobalRepo { PluginMasterUrl = s.Url, IsThirdParty = true }));
        }
        return Task.CompletedTask;
    }
    public Task<Local> InstallPluginAsync(GlobalRemote remote, bool testing, Dalamud.Plugin.PluginLoadReason reason)
    {
        var local = new Local { InternalName = remote.InternalName };
        local.Manifest.InstalledFromUrl = remote.SourceRepo.IsThirdParty ? remote.SourceRepo.PluginMasterUrl : "OFFICIAL";
        InstalledPlugins.Add(local);
        return Task.FromResult(local);
    }
    public void RemovePlugin(Local local) => InstalledPlugins.Remove(local);
}

internal sealed class CnRepoSetting
{
    public string Url { get; set; } = "";
    public bool IsEnabled { get; set; }
}
internal sealed class CnConfiguration
{
    public List<CnRepoSetting> RepoList { get; } = new();
    public bool DoPluginTest { get; set; }
    public int SaveCount { get; private set; }
    public void QueueSave() => SaveCount++;
}
internal sealed class CnRepo
{
    public static readonly IReadOnlyList<string> PresetRepos = new[] { "https://preset-cn.test/pluginmaster.json" };
    public string PluginMasterUrl { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public string State { get; set; } = "Success";
    public DateTimeOffset? LastSuccessfulRefresh { get; set; } = DateTimeOffset.UtcNow;
}
internal sealed class CnRemote
{
    public string InternalName { get; set; } = "CnProbe";
    public string Name => InternalName;
    public Version AssemblyVersion { get; set; } = new("1.2.3.4");
    public Version? TestingAssemblyVersion { get; set; }
    public int DalamudApiLevel { get; set; } = 15;
    public int? TestingDalamudApiLevel { get; set; }
    public bool IsTestingExclusive { get; set; }
    public required CnRepo SourceRepo { get; set; }
}
internal sealed class CnManager
{
    public CnConfiguration? Config { get; set; }
    public List<CnRepo> Repos { get; } = new();
    public List<CnRemote> AvailablePlugins { get; } = new();
    public List<Local> InstalledPlugins { get; } = new();
    public bool PluginsReady => true;
    public bool SafeMode { get; set; }
    public static int DalamudApiLevel => 15;
    public Task SetPluginReposFromConfigAsync(bool notify)
    {
        if (Config is not null)
        {
            Repos.Clear();
            Repos.AddRange(Config.RepoList.Where(s => s.IsEnabled).Select(s => new CnRepo { PluginMasterUrl = s.Url, IsEnabled = true }));
        }
        return Task.CompletedTask;
    }
    public Task<Local> InstallPluginAsync(CnRemote remote, bool testing, Dalamud.Plugin.PluginLoadReason reason)
    {
        var local = new Local { InternalName = remote.InternalName };
        local.Manifest.InstalledFromUrl = remote.SourceRepo.PluginMasterUrl;
        InstalledPlugins.Add(local);
        return Task.FromResult(local);
    }
    public void RemovePlugin(Local local) => InstalledPlugins.Remove(local);
}
