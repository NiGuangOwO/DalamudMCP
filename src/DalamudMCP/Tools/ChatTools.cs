using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DalamudMCP.Mcp;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>
/// Chat delivery and plugin lifecycle commands, both routed through the chat box.
/// Every tool here is mutating: without the mutating-tool gate an agent cannot type
/// into the game at all.
/// </summary>
internal static class ChatTools
{
    public static void Register(ToolRegistry registry, GameServices svc, CancellationToken lifetime)
    {
        registry.Add(
            "send_chat",
            "Send chat",
            "Send ordinary chat (say/yell/shout/party/alliance/fc/tell/echo). Refuses leading '/' (use slash_command) and messages over 500 UTF-8 bytes.",
            Json.Schema(
                ("message", "string", "Message body", true),
                ("channel", "string", "say/yell/shout/party/alliance/fc/tell/echo (default say)", false),
                ("target", "string", "Character name, only used with channel=tell", false)),
            args => SendChat(svc, args),
            mutating: true);

        registry.Add(
            "slash_command",
            "Run slash command",
            "Execute a game or plugin slash command starting with '/' (use send_chat for ordinary chat).",
            Json.Schema(
                ("command", "string", "The full command line, starting with '/'", true)),
            args => SlashCommand(svc, args),
            mutating: true);
    }

    private static JObject SlashCommand(GameServices svc, JObject args)
    {
        EnsureLoggedIn(svc);

        var command = args.Value<string>("command")?.Trim() ?? string.Empty;
        if (command.Length == 0)
            throw new ToolException("command is required");
        if (!command.StartsWith('/'))
            throw new ToolException("command must start with '/'");
        if (command.Any(char.IsControl))
            throw new ToolException("command must not contain control characters");
        if (Encoding.UTF8.GetByteCount(command) > 500)
            throw new ToolException("command exceeds 500 UTF-8 bytes");

        // Route through the command manager first so command aliases and plugin-registered
        // handlers resolve the same way they do for a typed line; fall back to the chat box
        // for anything the manager does not claim (macro-only or game-internal verbs).
        bool handled;
        try
        {
            handled = svc.CommandManager.ProcessCommand(command);
        }
        catch (Exception ex)
        {
            svc.LogDebug($"ProcessCommand threw for '{command}': {ex.GetType().Name}: {ex.Message}");
            handled = false;
        }

        if (!handled)
            handled = TrySend(svc, command);

        return new JObject
        {
            ["success"] = handled,
            ["command"] = command,
        };
    }

    private static JObject SendChat(GameServices svc, JObject args)
    {
        EnsureLoggedIn(svc);

        var message = args.Value<string>("message") ?? string.Empty;
        if (message.Length == 0)
            throw new ToolException("message is required");
        ValidateChatBody(message);

        var channel = (args.Value<string?>("channel") ?? "say").ToLowerInvariant();
        var target = args.Value<string?>("target")?.Trim() ?? string.Empty;

        var prefix = channel switch
        {
            "say" => "/s ",
            "yell" => "/y ",
            "shout" => "/sh ",
            "party" => "/p ",
            "alliance" => "/a ",
            "fc" => "/fc ",
            "tell" => $"/tell {target} ",
            "echo" => "/e ",
            _ => throw new ToolException(
                $"unknown channel '{channel}'; expected say/yell/shout/party/alliance/fc/tell/echo"),
        };

        if (channel == "tell")
        {
            if (target.Length == 0)
                throw new ToolException("channel 'tell' requires target");
            if (target.Any(char.IsControl))
                throw new ToolException("target must not contain control characters");
        }

        var full = prefix + message;
        if (Encoding.UTF8.GetByteCount(full) > 500)
            throw new ToolException("message exceeds 500 UTF-8 bytes after the channel prefix");

        return new JObject
        {
            ["success"] = TrySend(svc, full),
            ["channel"] = channel,
            ["message"] = message,
        };
    }

    internal static void ValidateChatBody(string message)
    {
        if (message.TrimStart().StartsWith('/'))
            throw new ToolException("send_chat refuses leading-slash text to prevent broadcasting commands; use slash_command instead");
        if (message.Contains('\r') || message.Contains('\n') || message.Contains('\0'))
            throw new ToolException("message must not contain line breaks or NUL");
    }

    // ------------------------------------------------------------------
    // Shared plumbing
    // ------------------------------------------------------------------

    /// <summary>Feeds a line through the chat box exactly as if the user had typed it.</summary>
    private static unsafe bool TrySend(GameServices svc, string message)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        if (bytes.Length > 500) return false;

        var uiModule = UIModule.Instance();
        if (uiModule is null) return false;

        using var utf8String = new Utf8String(bytes);
        uiModule->ProcessChatBoxEntry(&utf8String);
        return true;
    }

    private static void EnsureLoggedIn(GameServices svc)
    {
        if (!svc.ClientState.IsLoggedIn)
            throw new ToolException("not logged in");
    }
}
