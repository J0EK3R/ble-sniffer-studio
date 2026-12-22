// The built-in BLE protocol stack as a dissector module: link layer, L2CAP, ATT, SMP.
//
// Chain: table "frame" (key "ble") -> "l2cap" -> "l2cap.cid" (key = channel id as 4 hex digits) -> ATT / signaling / SMP.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Registers the BLE stack dissectors.
/// </summary>
public sealed class BleDissectorModule : IDissectorModule
{
    /// <inheritdoc />
    public void Register(IDissectorRegistrar registrar)
    {
        registrar.Register("frame", "ble", new LinkLayerDissector());
        registrar.Register("frame", "xn", new XnFrameDissector());
        registrar.Register("l2cap", "pdu", new L2capDissector());
        registrar.Register("l2cap.cid", "0004", new AttDissector());
        registrar.Register("l2cap.cid", "0005", new L2capSignalingDissector());
        registrar.Register("l2cap.cid", "0006", new SmpDissector());
    }
}
