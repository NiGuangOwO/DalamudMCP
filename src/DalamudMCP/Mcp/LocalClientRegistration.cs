using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Newtonsoft.Json;

namespace DalamudMCP.Mcp;

internal sealed record LocalClientAddress(Guid InstanceId, int ProcessId, long ProcessStartedUtcTicks, int Port)
{
    [JsonIgnore]
    public Uri Origin => new($"http://127.0.0.1:{Port}/");
}

/// <summary>Per-user advertisements contain only an instance identity and a loopback port.</summary>
internal sealed class LocalClientRegistration(string file) : IDisposable
{
    private static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolderOption.DoNotVerify), "DalamudMCP", "instances");

    public static LocalClientRegistration Publish(int port, Guid instanceId, string? directory = null)
    {
        directory ??= DefaultDirectory;
        Directory.CreateDirectory(directory);
        using var process = Process.GetCurrentProcess();
        var address = new LocalClientAddress(instanceId, process.Id, process.StartTime.ToUniversalTime().Ticks, port);
        var path = Path.Combine(directory, $"{instanceId:N}.json");
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonConvert.SerializeObject(address));
            File.Move(temporary, path);
        }
        finally { Delete(temporary); }
        return new LocalClientRegistration(path);
    }

    public static IEnumerable<LocalClientAddress> Read(string? directory = null)
    {
        directory ??= DefaultDirectory;
        if (!Directory.Exists(directory)) yield break;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            var address = ReadAddress(path);
            if (address is null) continue;
            if (IsCurrentProcess(address)) yield return address;
        }
    }

    private static LocalClientAddress? ReadAddress(string path)
    {
        if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id) || id == Guid.Empty) return null;
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 4096) return null;
            using var reader = new StreamReader(file);
            var address = JsonConvert.DeserializeObject<LocalClientAddress>(reader.ReadToEnd());
            return address is { ProcessId: > 0, Port: >= 1024 and <= 65535 } && address.InstanceId == id ? address : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static bool IsCurrentProcess(LocalClientAddress address)
    {
        try
        {
            using var process = Process.GetProcessById(address.ProcessId);
            return process.StartTime.ToUniversalTime().Ticks == address.ProcessStartedUtcTicks && !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    public void Dispose() => Delete(file);

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
