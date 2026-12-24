using System;
using System.Linq;
using System.Threading;
using Dalamud.Game.Command;
using Dalamud.Game.ClientState;
using Dalamud.Game.ClientState.Fates;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.ClientState.Party;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DalamudMCP.Chat;
using DalamudMCP.Events;
using DalamudMCP.Ipc;
using DalamudMCP.Logging;
using DalamudMCP.Mcp;
using DalamudMCP.Tools;
using DalamudMCP.Windows;

namespace DalamudMCP;

/// <summary>
/// Plugin entry point.
///
/// Live object graph:
///   Plugin
///     GameServices   - the Dalamud services every tool handler reads from
///     ToolRegistry   - the registered tools, with the mutating-tool gate wired to config
///     GameThread     - marshals every tool call onto the game's framework thread
///     McpServer      - the HTTP/MCP transport on 127.0.0.1:Port
///     ConfigWindow   - ImGui settings window (WindowSystem-managed)
///
/// The services arrive by constructor injection: Dalamud's container picks the constructor
/// whose parameters it can all resolve, so listing them is the registration.
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/dalamudmcp";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IPluginLog log;
    private readonly IFramework framework;
    private readonly IChatGui chatGui;
    private readonly ICommandManager commandManager;
    private readonly IToastGui toastGui;

    private readonly GameServices services;
    private readonly ToolRegistry registry;
    private readonly AddonProbeTools addonProbe;
    private readonly CombatRecorder combatRecorder;
    private readonly CombatFrameTools combatFrames;
    private readonly NetworkPacketTools networkPackets;
    private readonly ItemHoldingsTools itemHoldings;
    private readonly PluginInstallerTools pluginInstaller;
    private readonly RuntimeTools runtimeTools;
    private readonly ScreenshotTools screenshots;
    private readonly CancellationTokenSource inputLifetime = new();
    private readonly WindowSystem windowSystem = new("DalamudMCP");
    private readonly ConfigWindow configWindow;
    private readonly EventHub eventHub = new();
    private readonly ChatLogHub chatLogHub = new();
    private readonly DalamudLogHub dalamudLogHub = new();
    private readonly IpcHub ipcHub;

    // Recreated whenever the listener restarts so a changed port or framework timeout
    // takes effect without a plugin reload.
    private GameThread? gameThread;
    private LocalClientRegistration? localRegistration;
    private McpServer? server;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        IPluginLog log,
        IFramework framework,
        IClientState clientState,
        IObjectTable objectTable,
        IPartyList partyList,
        IPlayerState playerState,
        ITargetManager targetManager,
        ICondition condition,
        IDataManager dataManager,
        IGameGui gameGui,
        IChatGui chatGui,
        ICommandManager commandManager,
        IUnlockState unlockState,
        IFateTable fateTable,
        IToastGui toastGui,
        ISeStringEvaluator seStringEvaluator,
        IGameInventory gameInventory,
        IAetheryteList aetheryteList,
        ISigScanner sigScanner,
        IGameInteropProvider interop,
        IBuddyList buddyList,
        IDutyState dutyState,
        ITextureProvider textureProvider)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
        this.framework = framework;
        this.chatGui = chatGui;
        this.commandManager = commandManager;
        this.toastGui = toastGui;

        Config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Sanitize();

        // Pick the string table before anything user-facing is constructed. "auto"
        // follows the game client's language so a Chinese client gets Chinese UI.
        Localization.Initialize(Config.Language, clientState.ClientLanguage.ToString());

        services = new GameServices
        {
            Log = log,
            Framework = framework,
            ClientState = clientState,
            ObjectTable = objectTable,
            PartyList = partyList,
            PlayerState = playerState,
            TargetManager = targetManager,
            Condition = condition,
            DataManager = dataManager,
            GameGui = gameGui,
            ChatGui = chatGui,
            CommandManager = commandManager,
            UnlockState = unlockState,
            FateTable = fateTable,
            ToastGui = toastGui,
            SeStringEvaluator = seStringEvaluator,
            GameInventory = gameInventory,
            AetheryteList = aetheryteList,
            SigScanner = sigScanner,
            Interop = interop,
            BuddyList = buddyList,
            DutyState = dutyState,
            PluginInterface = pluginInterface,
            Config = Config,
        };

        registry = new ToolRegistry { AllowMutating = () => Config.AllowMutatingTools };
        ipcHub = new IpcHub(Config.IpcEndpoints.Select(e => new Ipc.IpcEndpoint
        {
            PluginName = e.PluginName,
            MethodName = e.MethodName,
            Signature = e.Signature,
            Description = e.Description,
        }));
        using (registry.Scope(Toolsets.Player))
        {
            ClientTools.Register(registry, services);
            StructTools.Register(registry, services);
            CooldownTools.Register(registry, services);
            BuddyTools.Register(registry, services);
            GearsetTools.Register(registry, services);
            QuestTools.Register(registry, services);
            TribalQuestTools.Register(registry, services);
        }
        using (registry.Scope(Toolsets.World))
        {
            ObjectTools.Register(registry, services);
            TetherTools.Register(registry, services);
        }
        using (registry.Scope(Toolsets.Inventory))
        {
            InventoryTools.Register(registry, services);
            _ = new ArmouryTools(registry, services, inputLifetime.Token);
            itemHoldings = new ItemHoldingsTools(registry, services);
            ItemStatTools.Register(registry, services);
        }
        using (registry.Scope(Toolsets.Data))
        {
            DataTools.Register(registry, services);
        }
        using (registry.Scope(Toolsets.Gameplay))
        {
            ControlTools.Register(registry, services, inputLifetime.Token);
            MovementTools.Register(registry, services);
            NavTools.Register(registry, services);
            MoveWorkflow.Register(registry, services, inputLifetime.Token);
            TeleportTools.Register(registry, services);
            NpcInteractionTools.Register(registry, services, inputLifetime.Token);
            StrikingDummyTools.Register(registry, services, inputLifetime.Token);
            MapQueryTools.Register(registry, services);
            LocalCooperation.Register(registry, () => Config.AuthToken, inputLifetime.Token);
            ChatTools.Register(registry, services, inputLifetime.Token);
        }
        using (registry.Scope(Toolsets.NativeUi))
        {
            UiTools.Register(registry, services, inputLifetime.Token);
            AddonModelTools.Register(registry, services, inputLifetime.Token);
            AddonButtonWorkflow.Register(registry, services, inputLifetime.Token);
            addonProbe = new AddonProbeTools(registry, services);
            CallbackTools.Register(registry, services);
        }
        using (registry.Scope(Toolsets.ImGui))
        {
            ImGuiInputTools.Register(registry, services);
            ImGuiMetricsTools.Register(registry);
            screenshots = new ScreenshotTools(registry, services);
            VisualInputTools.Register(registry, services, screenshots, inputLifetime.Token);
            GameWindowTools.Register(registry, services);
        }
        using (registry.Scope(Toolsets.Plugins))
        {
            PluginManagementTools.Register(registry, services);
            pluginInstaller = new PluginInstallerTools(registry, services);
            PluginDiscoveryTools.Register(registry, services);
            DevPluginTools.Register(registry, services);
            PluginBridgeTools.Register(registry, services, ipcHub);
        }
        using (registry.Scope(Toolsets.Runtime))
        {
            MemoryTools.Register(registry, services);
            runtimeTools = new RuntimeTools(registry, services);
        }
        using (registry.Scope(Toolsets.Network))
        {
            networkPackets = new NetworkPacketTools(registry, services);
        }
        using (registry.Scope(Toolsets.Combat))
        {
            combatRecorder = new CombatRecorder(registry, services, chatLogHub, inputLifetime.Token);
            combatFrames = new CombatFrameTools(registry, services);
        }
        using (registry.Scope(Toolsets.Events))
        {
            EventTools.Register(registry, services, eventHub);
        }
        using (registry.Scope(Toolsets.Core))
        {
            ChatLogTools.Register(registry, chatLogHub);
            DalamudLogTools.Register(registry, dalamudLogHub);
            AgentGuidance.Bundled.Register(registry);
        }
        CallbackProbe.Initialize(interop, sigScanner);

        configWindow = new ConfigWindow(this, textureProvider);
        windowSystem.AddWindow(configWindow);

        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += OpenConfig;

        commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = Localization.T("cmd.help"),
            ShowInHelp = true,
        });

        if (Config.Enabled && Config.AutoStart) StartServer();
        else LogInfo($"listener not started (enabled={Config.Enabled}, autoStart={Config.AutoStart})");
        networkPackets.StartStartupChecks();
    }

    public Configuration Config { get; }

    /// <summary>Exposed so the settings window can read the config directory.</summary>
    public IDalamudPluginInterface PluginInterface => pluginInterface;

    /// <summary>The live MCP server, or null while the listener is stopped.</summary>
    public McpServer? Server => server;

    public ToolRegistry Registry => registry;

    public bool IsRunning => server?.IsRunning == true;

    public int ActiveSessions => server?.ActiveSessions ?? 0;

    public int ToolCount => registry.Count;

    /// <summary>Endpoint an MCP client should connect to.</summary>
    public string Endpoint => $"http://127.0.0.1:{(IsRunning ? server!.Port : Config.Port)}/mcp";

    public void SaveConfig()
    {
        Config.Sanitize();
        Config.Save(pluginInterface);
    }

    public void OpenConfig() => configWindow.IsOpen = true;

    /// <summary>Chat feedback for settings-window actions.</summary>
    public void Notify(string message) => Print(message);

    public void LogError(string message) => log.Error("[DalamudMCP] {Message}", message);

    /// <summary>Starts (or restarts) the listener on the configured port.</summary>
    public void StartServer()
    {
        StopServer();

        try
        {
            gameThread = new GameThread(framework, LogDebug, TimeSpan.FromSeconds(Config.FrameworkTimeoutSeconds));
            server = new McpServer(registry, gameThread, LogDebug)
            {
                // Read live so editing the token or exposure mode takes effect without a restart.
                TokenProvider = () => string.IsNullOrEmpty(Config.AuthToken) ? null : Config.AuthToken,
                DefaultExposureMode = () => Config.ToolExposureMode,
                DefaultToolsets = () => Config.EnabledToolsets,
                LogRequests = () => Config.LogRequests,
                GuidanceMetadataProvider = () => (Newtonsoft.Json.Linq.JObject)AgentGuidance.Bundled.Manifest.DeepClone(),
                GuidanceInstructions = AgentGuidance.Bundled.BootstrapInstructions,
            };

            server.Start(Config.Port, useAvailablePortOnConflict: true);

            try { localRegistration = LocalClientRegistration.Publish(server.Port, server.LocalInstanceId); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                LogError($"could not publish local MCP instance: {ex.GetType().Name}: {ex.Message}");
            }

            // Side channels live with the listener: the event collector records nothing
            // and the push channel is unreachable while the server is down. Each is
            // guarded separately — a bridge failure must not take the listener down.
            try
            {
                eventHub.Start(services, Config.EventCollection);
            }
            catch (Exception ex)
            {
                LogError($"event collector failed to start: {ex.GetType().Name}: {ex.Message}");
            }

            try
            {
                ipcHub.Start(pluginInterface);
            }
            catch (Exception ex)
            {
                LogError($"push channel failed to start: {ex.GetType().Name}: {ex.Message}");
            }

            try
            {
                chatLogHub.Start(chatGui);
            }
            catch (Exception ex)
            {
                LogError($"chat log failed to start: {ex.GetType().Name}: {ex.Message}");
            }

            LogInfo($"MCP server listening on http://127.0.0.1:{server.Port}/mcp ({registry.Tools.Count} tools)");
        }
        catch (Exception ex)
        {
            LogError($"failed to start MCP server on port {Config.Port}: {ex.GetType().Name}: {ex.Message}");
            toastGui.ShowError(Localization.T("toast.bindFailed", Config.Port));

            localRegistration?.Dispose();
            localRegistration = null;
            server?.Dispose();
            server = null;
            gameThread?.Dispose();
            gameThread = null;
        }
    }

    public void StopServer()
    {
        localRegistration?.Dispose();
        localRegistration = null;
        if (server is not null)
        {
            try
            {
                server.Stop();
                server.Dispose();
            }
            catch (Exception ex)
            {
                LogError($"error while stopping MCP server: {ex.GetType().Name}: {ex.Message}");
            }

            server = null;
            LogInfo("MCP server stopped");
        }

        eventHub.Stop();
        combatFrames.Stop();
        chatLogHub.Stop();
        ipcHub.Stop();
        gameThread?.Dispose();
        gameThread = null;
    }

    private void OnCommand(string command, string arguments)
    {
        var argument = (arguments ?? string.Empty).Trim();
        var verb = argument.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        switch (verb.Length > 0 ? verb[0].ToLowerInvariant() : string.Empty)
        {
            case "":
            case "config":
            case "settings":
                OpenConfig();
                break;

            case "start":
                StartServer();
                Print(IsRunning
                    ? Localization.T("cmd.listeningOn", Endpoint)
                    : Localization.T("cmd.startFailed", Config.Port));
                break;

            case "stop":
                StopServer();
                Print(Localization.T("cmd.stopped"));
                break;

            case "restart":
                StartServer();
                Print(IsRunning ? Localization.T("cmd.restartedOn", Endpoint) : Localization.T("cmd.restartFailed"));
                break;

            case "status":
                Print(IsRunning
                    ? Localization.T("cmd.statusRunning", Endpoint, ToolCount, ActiveSessions,
                        string.IsNullOrEmpty(Config.AuthToken) ? Localization.T("ui.authOnOffOff") : Localization.T("ui.authOnOff"))
                    : Localization.T("cmd.statusStopped", Config.Port));
                break;

            case "port":
                if (verb.Length > 1 && int.TryParse(verb[1], out var port) && port is >= 1024 and <= 65535)
                {
                    Config.Port = port;
                    SaveConfig();
                    if (IsRunning) StartServer();
                    Print(Localization.T("cmd.portSet", port,
                        IsRunning ? Localization.T("cmd.portRestarted") : Localization.T("cmd.portNotRunning")));
                }
                else
                {
                    Print(Localization.T("cmd.portUsage", CommandName));
                }

                break;

            case "tools":
                Print(Localization.T("cmd.toolsRegistered", ToolCount,
                    string.Join(", ", registry.Tools.Select(t => t.Name))));
                break;

            default:
                Print(Localization.T("cmd.unknownSubcommand", verb[0]));
                break;
        }
    }

    private void Print(string message) => chatGui.Print($"[DalamudMCP] {message}", "DalamudMCP", null);

    private void LogInfo(string message) => log.Information("[DalamudMCP] {Message}", message);

    private void LogDebug(string message) => log.Debug("[DalamudMCP] {Message}", message);

    public void Dispose()
    {
        inputLifetime.Cancel();
        StopServer();

        void SafeDispose(Action action, string label)
        {
            try { action(); }
            catch (Exception ex) { LogError($"error while disposing {label}: {ex.GetType().Name}: {ex.Message}"); }
        }

        SafeDispose(() => AtkEventProbe.Disable(), "AtkEventProbe");
        SafeDispose(() => CallbackProbe.Disable(), "CallbackProbe");
        SafeDispose(() => ImGuiInputTools.Unregister(), "ImGuiInputTools");
        SafeDispose(() => screenshots.Dispose(), "screenshots");
        SafeDispose(() => runtimeTools.Dispose(), "runtimeTools");
        SafeDispose(() => pluginInstaller.Dispose(), "pluginInstaller");
        SafeDispose(() => dalamudLogHub.Dispose(), "dalamudLogHub");
        SafeDispose(() => itemHoldings.Dispose(), "itemHoldings");
        SafeDispose(() => combatRecorder.Dispose(), "combatRecorder");
        SafeDispose(() => combatFrames.Dispose(), "combatFrames");
        SafeDispose(() => networkPackets.Dispose(), "networkPackets");
        SafeDispose(() => addonProbe.Dispose(), "addonProbe");
        SafeDispose(() => commandManager.RemoveHandler(CommandName), "commandHandler");
        SafeDispose(() => pluginInterface.UiBuilder.Draw -= windowSystem.Draw, "UiBuilder.Draw");
        SafeDispose(() => pluginInterface.UiBuilder.OpenConfigUi -= OpenConfig, "UiBuilder.OpenConfigUi");
        SafeDispose(() => windowSystem.RemoveAllWindows(), "windowSystem");
        SafeDispose(() => eventHub.Dispose(), "eventHub");
        SafeDispose(() => chatLogHub.Dispose(), "chatLogHub");
        SafeDispose(() => ipcHub.Dispose(), "ipcHub");
        SafeDispose(() => LocalMcpPeer.ResetSharedHttp(), "LocalMcpPeer");
        SafeDispose(() => inputLifetime.Dispose(), "inputLifetime");
    }
}
