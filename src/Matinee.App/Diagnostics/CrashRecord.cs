using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Matinee.Core.Storage;

namespace Matinee.App.Diagnostics;

/// <summary>One crash: what Matinee itself noted as it went down, what Windows recorded, or both.</summary>
/// <param name="Module">The file it happened in, as Windows names it (<c>libmpv-2.dll</c>).</param>
/// <param name="Code">Windows' error code (<c>c0000005</c>).</param>
/// <param name="Error">The .NET exception with its stack, masked.</param>
public sealed record CrashRecord(DateTimeOffset Time, int ProcessId, string? Version, string? Module = null,
    string? Code = null, string? Error = null)
{
    /// <summary>A file of one copy of Matinee: an installed one and a zip share the data folder, but not their crashes.</summary>
    internal static string FileOf(string exePath, string logDirectory, string name)
    {
        var copy = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(exePath.ToUpperInvariant())).AsSpan(0, 4));
        return Path.Combine(logDirectory, $"{name}-{copy}.json");
    }

    /// <summary>The crash this copy noted itself and no start has taken over yet; null when there is none, or it can't be read.</summary>
    public static CrashRecord? ReadFrom(string logDirectory, string exePath) =>
        AtomicJsonFile.Read(FileOf(exePath, logDirectory, "crash"), CrashJsonContext.Default.CrashRecord);

    public void WriteTo(string logDirectory, string exePath) =>
        AtomicJsonFile.Write(FileOf(exePath, logDirectory, "crash"), this, CrashJsonContext.Default.CrashRecord);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(CrashRecord))]
[JsonSerializable(typeof(CrashWatchState))]
internal sealed partial class CrashJsonContext : JsonSerializerContext;
