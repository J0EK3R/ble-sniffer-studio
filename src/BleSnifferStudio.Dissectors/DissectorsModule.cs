// Registration of the vendor dissectors with the dissector registry.

using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.Dissectors;

/// <summary>
/// The vendor protocol dissectors as a module: they claim advertising data (table <c>ble.adv</c>) by heuristic.
/// </summary>
public sealed class DissectorsModule : IDissectorModule, IFieldProvider
{
    private readonly MouldKingDissector _mouldKing = new();
    private readonly PowerBoxDissector _powerBox = new();
    private readonly CaDADissector _cada = new();
    private readonly XnHandsetDissector _handsets = new();
    private readonly HubGattDissector _hubGatt = new();

    /// <inheritdoc />
    public void Register(IDissectorRegistrar registrar)
    {
        registrar.RegisterHeuristic("ble.adv", _mouldKing, 50);
        registrar.RegisterHeuristic("ble.adv", _powerBox, 50);
        registrar.RegisterHeuristic("ble.adv", _cada, 50);
        registrar.RegisterHeuristic("xn.payload", _handsets, 50);
        registrar.RegisterFramer(new MkhFramer());
        registrar.Register("att.value", "AE3B", _hubGatt);
        registrar.Register("att.value", "AE3C", _hubGatt);
    }

    /// <inheritdoc />
    public IEnumerable<string> FieldNames => _mouldKing.FieldNames().Concat(_powerBox.FieldNames()).Concat(CaDADissector.FieldNames()).Concat(XnHandsetDissector.FieldNames()).Concat(HubGattDissector.FieldNames());
}
