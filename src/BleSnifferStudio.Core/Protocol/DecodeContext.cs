// How captured frames are interpreted; one instance per configuration generation.

namespace BleSnifferStudio.Protocol;

/// <summary>
/// Interpretation rules for XN297L captures (address length, payload length, scrambler, ...).
/// The engine swaps the context right after the dongle acknowledged <c>stop</c>; every frame remembers the
/// generation it was decoded with.
/// </summary>
/// <param name="Gen">Configuration generation, incremented on every apply.</param>
/// <param name="Mode">"ble" or "xn297l".</param>
/// <param name="AddrLen">XN297L address length (raw capture: sync word length).</param>
/// <param name="PayloadLen">Payload length, 0 = search the length via CRC.</param>
/// <param name="Scrambled">Scrambler enabled on the transmitter.</param>
/// <param name="Promiscuous">Promiscuous capture (the preamble is part of the captured bytes).</param>
/// <param name="Raw">Raw capture: bytes start with the sync word, no XN297L decoding.</param>
/// <param name="Rate">Index into <see cref="Xn297l.Rates"/>.</param>
public sealed record DecodeContext(
    int Gen = 0,
    string Mode = "ble",
    int AddrLen = 5,
    int PayloadLen = 0,
    bool Scrambled = true,
    bool Promiscuous = false,
    bool Raw = false,
    int Rate = 0);
