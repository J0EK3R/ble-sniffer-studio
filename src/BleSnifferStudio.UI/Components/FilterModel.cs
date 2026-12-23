// Form model of the filter bar and its translation into the MCP filter object.

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using BleSnifferStudio.Storage;

namespace BleSnifferStudio.UI.Components;

/// <summary>
/// The fields of the filter bar. <see cref="Build"/> turns them into the same filter object the MCP tools take, and
/// <see cref="Validate"/> reports problems with the same texts MCP uses.
/// </summary>
public sealed class FilterModel
{
    /// <summary>Frame kind (ble, xn, mark, conn) or empty.</summary>
    public string Kind { get; set; } = "";

    /// <summary>Advertiser address.</summary>
    public string Mac { get; set; } = "";

    /// <summary>Access address.</summary>
    public string Aa { get; set; } = "";

    /// <summary>Device name (substring).</summary>
    public string Name { get; set; } = "";

    /// <summary>Radio channel.</summary>
    public string Channel { get; set; } = "";

    /// <summary>Lowest RSSI.</summary>
    public string RssiMin { get; set; } = "";

    /// <summary>Highest RSSI.</summary>
    public string RssiMax { get; set; } = "";

    /// <summary>CRC: empty, "true" or "false".</summary>
    public string CrcOk { get; set; } = "";

    /// <summary>PDU type.</summary>
    public string Pdu { get; set; } = "";

    /// <summary>Hex pattern with ?? wildcards.</summary>
    public string Hex { get; set; } = "";

    /// <summary>Dongle id (several dongles only) or empty.</summary>
    public string Dongle { get; set; } = "";

    /// <summary>JSON mode: the filter as pasted by the user.</summary>
    public string JsonText { get; set; } = "";

    /// <summary>True when <see cref="JsonText"/> is used instead of the fields.</summary>
    public bool JsonMode { get; set; }

    /// <summary>
    /// Builds the filter object; throws <see cref="FilterException"/> for input that is not valid JSON or a number.
    /// </summary>
    public JsonObject Build()
    {
        if (JsonMode)
        {
            if (string.IsNullOrWhiteSpace(JsonText))
            {
                return [];
            }

            return Model.Json.TryParse(JsonText) is JsonObject o ? o : throw new FilterException("filter must be a JSON object");
        }

        var filter = new JsonObject();
        Put(filter, "kind", Kind);
        Put(filter, "mac", Mac);
        Put(filter, "aa", Aa);
        Put(filter, "name", Name);
        PutInt(filter, "channel", Channel);
        PutInt(filter, "rssi_min", RssiMin);
        PutInt(filter, "rssi_max", RssiMax);
        if (CrcOk is "true" or "false")
        {
            filter["crc_ok"] = CrcOk == "true";
        }

        Put(filter, "pdu", Pdu);
        Put(filter, "hex", Hex);
        Put(filter, FrameFilter.DongleKey, Dongle);
        return filter;
    }

    /// <summary>
    /// Builds and compiles the filter; returns the error text or null.
    /// </summary>
    public string? Validate(out JsonObject filter)
    {
        filter = [];
        try
        {
            filter = Build();
            FrameFilter.Compile(filter);
            return null;
        }
        catch (FilterException ex)
        {
            return ex.Message;
        }
    }

    private static void Put(JsonObject filter, string key, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            filter[key] = value.Trim();
        }
    }

    private static void PutInt(JsonObject filter, string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        filter[key] = int.TryParse(value.Trim(), out var n) ? n : throw new FilterException($"'{key}' must be an integer");
    }
}
