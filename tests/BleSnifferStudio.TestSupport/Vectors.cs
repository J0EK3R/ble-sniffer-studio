// Loader for the golden vectors generated from the Python bridge (tests/vectors/*.json).

using System.Text.Json.Nodes;

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// Reads golden vector files that are copied next to the test assemblies.
/// </summary>
public static class Vectors
{
    /// <summary>
    /// Loads <c>vectors/&lt;name&gt;</c> from the output folder and parses it.
    /// </summary>
    public static JsonNode Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "vectors", name);
        return JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException(name);
    }

    /// <summary>
    /// Converts a hex string from a vector into bytes (empty string = no bytes).
    /// </summary>
    public static byte[] Hex(string? hex) => string.IsNullOrEmpty(hex) ? [] : Convert.FromHexString(hex);
}
