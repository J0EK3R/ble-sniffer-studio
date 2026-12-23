// The UI's "Save as startup configuration" button.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI;

namespace BleSnifferStudio.Host;

/// <summary>
/// Writes [sniffer.initial] into the config file (a .bak copy of the old file is made first).
/// </summary>
public sealed class ConfigFileSaver(string path) : IStartupConfigSaver
{
    /// <inheritdoc />
    public string Save(JsonObject initial) => Save(initial, null);

    /// <inheritdoc />
    public string Save(JsonObject initial, string? dongle)
    {
        var backup = ConfigFileWriter.SaveInitial(path, initial, dongle);
        return backup is null
            ? $"saved to {Path.GetFullPath(path)} (new file)"
            : $"saved to {Path.GetFullPath(path)}; the previous file is kept as {backup}";
    }
}
