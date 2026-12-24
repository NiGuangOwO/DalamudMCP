using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DalamudMCP.Mcp;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>Bounded operations; a client timeout never releases an in-flight installer operation.</summary>
internal sealed class PluginInstallerTools : IDisposable
{
    private readonly IPluginInstallerBackend backend;
    private readonly Func<bool> allowed;
    private readonly object sync = new();
    private readonly List<JObject> operations = new();
    private bool running;
    private volatile bool disposed;

    public PluginInstallerTools(ToolRegistry registry, GameServices services)
        : this(registry, new DalamudInstallerBackend(services), () => services.Config.AllowMutatingTools) { }

    internal PluginInstallerTools(ToolRegistry registry, IPluginInstallerBackend backend, Func<bool> allowed)
    {
        this.backend = backend;
        this.allowed = allowed;
        registry.Add("plugin_installer_query", "Query plugin repositories, catalog, or operation",
            "List configured repositories (repositories), search cached installable plugins (available), or read an installer operation (operation).",
            Json.SchemaWithEnum("action", new[] { "repositories", "available", "operation" }, "Query operation.", true,
                ("query", "string", "Name/internal name substring (max 128).", false),
                ("repositoryUrl", "string", "Optional exact repository URL.", false),
                ("cursor", "integer", "Offset (default 0).", false),
                ("limit", "integer", "Page size 1-100 (default 50).", false),
                ("operationId", "string", "Operation ID (omit for newest).", false)),
            args => args.Value<string>("action") switch
            {
                "repositories" => Page(backend.Repositories(), args, "repositories"),
                "available" => Available(args),
                "operation" => Operation(args.Value<string>("operationId")),
                _ => throw new ToolException("action must be one of: repositories, available, operation"),
            });

        registry.AddAsync("plugin_installer_manage", "Manage plugin repositories or repository plugins",
            "Add/remove/enable/refresh third-party repositories or install/uninstall/disable repository plugins (refuses MCP host). Poll operationId via plugin_installer_query(action=operation).",
            Json.SchemaWithEnum("action",
                new[] { "add_repository", "remove_repository", "set_repository_enabled", "refresh_repositories", "install", "uninstall", "disable" },
                "Installer mutation.", true,
                ("url", "string", "Exact HTTP(S) repository URL.", false),
                ("enabled", "boolean", "Desired enabled state (add default true).", false),
                ("internalName", "string", "Exact plugin internal name.", false),
                ("repositoryUrl", "string", "Exact source index URL (for install).", false),
                ("expectedVersion", "string", "Exact discovered version.", false),
                ("testing", "boolean", "Use testing version on install (default false).", false)),
            args => args.Value<string>("action") switch
            {
                "add_repository" => Start("add_repository", new JObject { ["url"] = Url(args, "url"), ["enabled"] = Boolean(args, "enabled", true) }),
                "remove_repository" => Start("remove_repository", new JObject { ["url"] = Url(args, "url") }),
                "set_repository_enabled" => Start("set_repository_enabled", new JObject { ["url"] = Url(args, "url"), ["enabled"] = Boolean(args, "enabled") }),
                "refresh_repositories" => Start("refresh_repositories", new JObject()),
                "install" => Start("install", PluginArguments(args, true)),
                "uninstall" => Start("uninstall", PluginArguments(args, false)),
                "disable" => Start("disable", PluginArguments(args, false)),
                _ => throw new ToolException("action must be one of: add_repository, remove_repository, set_repository_enabled, refresh_repositories, install, uninstall, disable"),
            }, mutating: true);
    }

    private object Available(JObject args)
    {
        var query = args.Value<string>("query") ?? "";
        if (query.Length > 128) throw new ToolException("query is limited to 128 characters");
        var url = args["repositoryUrl"] is null ? null : Url(args, "repositoryUrl");
        return Page(backend.Available().Where(p =>
            (query.Length == 0 || new[] { "name", "internalName" }.Any(k => p.Value<string>(k)?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)) &&
            (url is null || SameUrl(p.Value<string>("repositoryUrl"), url))).ToArray(), args, "plugins");
    }

    private static JObject Page(IReadOnlyList<JObject> rows, JObject args, string key)
    {
        var cursor = Integer(args, "cursor", 0);
        var limit = Integer(args, "limit", 50);
        if (cursor < 0 || limit is < 1 or > 100) throw new ToolException("cursor must be >= 0 and limit 1-100");
        var page = rows.Skip(cursor).Take(limit).ToArray();
        return new JObject { ["total"] = rows.Count, ["count"] = page.Length,
            ["nextCursor"] = cursor < rows.Count - page.Length ? cursor + page.Length : null, [key] = new JArray(page) };
    }

    private static JObject PluginArguments(JObject args, bool install)
    {
        var name = Text(args, "internalName", 128);
        if (name.Equals("DalamudMCP", StringComparison.OrdinalIgnoreCase)) throw new ToolException("the MCP host cannot install or uninstall itself");
        var version = Text(args, "expectedVersion", 64);
        if (!Version.TryParse(version, out _)) throw new ToolException("expectedVersion must be a version from plugin discovery");
        var result = new JObject { ["internalName"] = name, ["expectedVersion"] = version };
        if (install) { result["repositoryUrl"] = Url(args, "repositoryUrl"); result["testing"] = Boolean(args, "testing", false); }
        return result;
    }

    internal void CheckMutation()
    {
        if (disposed || !allowed()) throw new ToolException("installer stopped or mutating tools disabled; an already-started Dalamud task cannot be cancelled");
    }

    private Task<object?> Start(string kind, JObject args)
    {
        JObject operation;
        lock (sync)
        {
            CheckMutation();
            if (running) throw new ToolException("a plugin installer operation is already running; use plugin_installer_query(action=operation) before retrying");
            running = true;
            operation = new JObject { ["operationId"] = Guid.NewGuid().ToString("N"), ["kind"] = kind,
                ["target"] = args.DeepClone(), ["status"] = "running", ["terminal"] = false, ["startedAt"] = DateTimeOffset.UtcNow.ToString("O") };
            operations.Add(operation);
            if (operations.Count > 20) operations.RemoveAt(0);
        }
        _ = Task.Run(async () =>
        {
            JObject? result = null;
            string? error = null;
            try { CheckMutation(); result = await backend.Execute(kind, args, CheckMutation); }
            catch (Exception ex) { error = ex.GetBaseException().Message; if (error.Length > 2048) error = error[..2048]; }
            lock (sync)
            {
                operation["status"] = error is null ? "succeeded" : "failed";
                operation["terminal"] = true;
                operation["finishedAt"] = DateTimeOffset.UtcNow.ToString("O");
                if (result is not null) operation["result"] = result;
                if (error is not null) { operation["error"] = error; operation["stateMayHaveChanged"] = true; }
                running = false;
            }
        });
        lock (sync) return Task.FromResult<object?>(operation.DeepClone());
    }

    internal JObject Operation(string? id)
    {
        if (id?.Length > 64) throw new ToolException("invalid operationId");
        lock (sync)
        {
            var operation = id is null ? operations.LastOrDefault() : operations.SingleOrDefault(p => p.Value<string>("operationId") == id);
            return (JObject?)operation?.DeepClone() ?? new JObject { ["available"] = false, ["reason"] = "operation not retained in this MCP host session" };
        }
    }

    internal static string Text(JObject args, string key, int max)
    {
        if (args[key]?.Type != JTokenType.String || string.IsNullOrWhiteSpace(args.Value<string>(key)) || args.Value<string>(key)!.Length > max)
            throw new ToolException($"{key} must be a nonempty string, max {max} characters");
        return args.Value<string>(key)!;
    }

    internal static bool Boolean(JObject args, string key, bool? fallback = null)
    {
        if (args[key] is null && fallback.HasValue) return fallback.Value;
        if (args[key]?.Type != JTokenType.Boolean) throw new ToolException(key + " must be a JSON boolean");
        return args.Value<bool>(key);
    }

    private static int Integer(JObject args, string key, int fallback)
    {
        if (args[key] is null) return fallback;
        if (args[key]?.Type != JTokenType.Integer || !int.TryParse(args[key]!.ToString(), out var value)) throw new ToolException(key + " must be an integer");
        return value;
    }

    internal static string Url(JObject args, string key) => NormalizeUrl(Text(args, key, 2048));
    internal static string NormalizeUrl(string value)
    {
        if (value.Length > 2048 || value != value.Trim() || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new ToolException("repository URL must be absolute HTTP(S), max 2048 characters, without whitespace, credentials or fragment");
        return uri.AbsoluteUri;
    }
    internal static bool SameUrl(string? left, string? right)
    {
        if (left is null || right is null) return false;
        try { return NormalizeUrl(left) == NormalizeUrl(right); }
        catch (ToolException) { return left == right; }
    }

    public void Dispose() { lock (sync) disposed = true; }
}

internal interface IPluginInstallerBackend
{
    IReadOnlyList<JObject> Repositories();
    IReadOnlyList<JObject> Available();
    Task<JObject> Execute(string kind, JObject args, Action checkMutation);
}
