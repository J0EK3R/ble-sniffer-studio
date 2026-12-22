#!/usr/bin/env python3
"""
Generate the golden test vectors of ble-sniffer-studio from a checkout of the Python bridge.

Usage:  python tools/export-vectors.py <path to ble-sniffer-bridge checkout> [output directory]

The checkout is only read (nothing is written into it). The generated JSON files are committed under
tests/vectors, so building and testing the C# solution never needs Python. The manifest records the
Python package version and the git commit the vectors were produced from.
"""

import io
import json
import os
import subprocess
import sys

CHECKOUT = os.path.abspath(sys.argv[1])
OUT = os.path.abspath(sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(__file__), "..", "tests", "vectors"))
sys.dont_write_bytecode = True
sys.path[:0] = [os.path.join(CHECKOUT, "src"), os.path.join(CHECKOUT, "tests")]

from xn_reference import reference_frame  # noqa: E402  (test helper of the bridge: independent XN297L encoder)

from ble_sniffer_bridge import __version__, ble_pdu, ble_phdr, xn297l  # noqa: E402
from ble_sniffer_bridge import sniffer_config as sc  # noqa: E402
from ble_sniffer_bridge import mqtt_publisher, pcapwriter, tools  # noqa: E402
from ble_sniffer_bridge.decoder import Decoder  # noqa: E402
from ble_sniffer_bridge.devices import DeviceRegistry  # noqa: E402
from ble_sniffer_bridge.filters import FilterError, compile_filter  # noqa: E402
from ble_sniffer_bridge.model import KIND_MARK  # noqa: E402
from ble_sniffer_bridge.ringbuffer import FrameBuffer  # noqa: E402

RX0 = 1_700_000_000_000_000


def write(name, data):
    """Write one vector file."""
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, name), "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, indent=1, ensure_ascii=False)
        f.write("\n")


def adv_hex(header0, payload, crc="ABCDEF"):
    """Hex of an advertising LL packet as the firmware reports it."""
    return "D6BE898E" + bytes([header0, len(payload)]).hex().upper() + payload.hex().upper() + crc


def data_hex(aa, header0, payload, crc="010203"):
    """Hex of a data channel packet (access address in display order)."""
    return bytes.fromhex(aa)[::-1].hex().upper() + bytes([header0, len(payload)]).hex().upper() + payload.hex().upper() + crc


def b_line(t, ch, rssi, flags, hexdata, phy=1, evt=0):
    return f"B {t} {ch} {rssi} {phy} {flags:02X} {evt} {hexdata}"


def xn_line(t, ch, rssi, addr, payload, promiscuous=True):
    frame = reference_frame(addr, payload)
    return f"P {t} {ch} {rssi} {(frame if promiscuous else frame[3:]).hex().upper()}"


# ---------------------------------------------------------------- event streams

def ble_events():
    """BLE stream: advertising variants, data channel packets, connection events, marks, malformed lines."""
    name = bytes.fromhex("665544332211") + bytes([2, 1, 6, 5, 9]) + b"Test"
    short = bytes.fromhex("BBAA99887766") + bytes([2, 1, 6, 4, 8]) + b"Sho"
    scan_req = bytes.fromhex("AABBCCDDEEFF") + bytes.fromhex("665544332211")
    connect = bytes.fromhex("AABBCCDDEEFF") + bytes.fromhex("665544332211") + bytes(22)
    ext = bytes([0x07 << 0 | 0x00]) + bytes([0x01]) + bytes.fromhex("665544332211") + b"\x00"
    return [
        {"config": {"mode": "ble"}, "gen": 1},
        {"line": b_line(4294967000, 37, -58, 0x01, adv_hex(0x40, name))},
        {"line": b_line(4294967200, 38, -60, 0x01, adv_hex(0x00, bytes.fromhex("BBAA99887766") + bytes([2, 1, 6])))},
        {"line": b_line(4294967290, 39, -61, 0x01, adv_hex(0x00, short))},
        {"line": b_line(100, 37, -75, 0x00, adv_hex(0x42, name, "000000"))},
        {"line": b_line(300, 37, -70, 0x01, adv_hex(0x03, scan_req))},
        {"line": b_line(500, 38, -62, 0x01, adv_hex(0x45, connect))},
        {"line": b_line(700, 39, -64, 0x01, adv_hex(0x07, ext))},
        {"line": b_line(900, 37, -65, 0x01, adv_hex(0x4F, bytes(8)))},
        {"line": b_line(1000, 37, -66, 0x01, "D6BE898E4002")},
        {"mark": "before-connect", "rx_us": RX0 + 1_000_100},
        {"line": "I conn new aa=50655a21 int=24 to=200 lat=0 hop=7 chsel=2 sca=5 map=FFFFFFFF1F t=1100"},
        {"line": "I conn upd int=25 to=200 lat=1 evt=9"},
        {"line": b_line(1200, 12, -61, 0x07 | 0x20, data_hex("50655A21", 0x03, bytes([0x02, 0x13])), evt=1)},
        {"line": b_line(1300, 12, -62, 0x05, data_hex("50655A21", 0x02, bytes(range(9))), evt=1)},
        {"line": b_line(1400, 13, -63, 0x05 | 0x40, data_hex("50655A21", 0x11, b""), evt=2)},
        {"line": b_line(1500, 13, -63, 0x06, data_hex("50655A21", 0x01, bytes([1, 2, 3])), evt=2)},
        {"line": b_line(1600, 13, -63, 0x07, data_hex("50655A21", 0x03, bytes([0x63])), evt=2)},
        {"line": "I drop n=3"},
        {"line": "I conn lost aa=50655A21 reason=timeout"},
        {"mark": "after-connect \u00e4\u00f6", "rx_us": RX0 + 1_500_000},
        {"line": "I version=2.1.0 mode=ble"},
        {"line": "I something odd"},
        {"line": "B 1 2 3"},
        {"line": "B 5 40 -50 1 01 0 D6BE898E4000ABCDEF"},
        {"line": "garbage"},
        {"line": "P 1 2 3 zz"},
    ]


def xn_events():
    """XN297L stream: promiscuous (CRC search), address mode with fixed length, raw capture, bad CRC."""
    a1 = bytes([0xC1, 0xC2, 0xC3, 0xC4, 0xC5])
    p1 = bytes([0xAD, 0x12, 0x34, 0x80, 0x80, 0x80, 0x4F, 0x52])
    p2 = bytes([0x7D, 0x12, 0x34, 0x88, 0x88, 0x88, 0x88, 0x88, 0x88, 0x82])
    broken = bytearray(reference_frame(a1, p1))
    broken[-1] ^= 0x55
    return [
        {"config": {"mode": "xn297l", "sync_mode": "promiscuous", "address_length": 5}, "gen": 1},
        {"line": xn_line(1000, 2, -55, a1, p1)},
        {"line": xn_line(2000, 26, -56, a1, p2)},
        {"line": xn_line(3000, 80, -57, bytes([0x11, 0x22, 0x33]), bytes([0x01]))},
        {"line": f"P 3500 2 -60 {bytes(broken).hex().upper()}"},
        {"line": "P 3600 2 -61 0102030405"},
        {"mark": "m1", "rx_us": RX0 + 4_000_000},
        {"config": {"mode": "xn297l", "sync_mode": "address", "address": "C1C2C3C4C5", "payload_length": 8}, "gen": 2},
        {"line": xn_line(10000, 2, -50, a1, p1, promiscuous=False)},
        {"line": xn_line(11000, 2, -51, a1, p1[:7] + b"\x00", promiscuous=False)},
        {"config": {"mode": "xn297l", "sync_mode": "raw", "sync": "AAAAAA", "raw_length": 8}, "gen": 3},
        {"line": "P 20000 26 -66 AAAAAA0102030405060708"},
        {"line": "P 21000 26 -66 AA"},
        {"line": "I drop n=2"},
    ]


def run_stream(events):
    """Run events through the Python decoder; returns (frames, event records for the C# side)."""
    decoder, buf, frames, records = Decoder(), FrameBuffer(1000), [], []
    rx = RX0
    config = sc.SnifferConfig()
    for ev in events:
        rec = dict(ev)
        if "config" in ev:
            config = sc.merge(sc.SnifferConfig(), ev["config"])
            ctx = sc.decode_context(config, ev["gen"])
            decoder.set_context(ctx)
            decoder.reset_timebase()
            rec["commands"] = sc.build_commands(config)
        elif "mark" in ev:
            frame = decoder.host_frame(KIND_MARK, ev["rx_us"])
            frame.label = ev["mark"]
            buf.append(frame)
            frames.append(frame)
        else:
            rx += 1000
            rec["rx_us"] = rx
            out = decoder.decode_line(ev["line"], rx)
            rec["decoded"] = None if out is None else len(out)
            for frame in out or []:
                buf.append(frame)
                frames.append(frame)
        records.append(rec)
    return frames, records


def frame_vectors(frames):
    """Per frame: JSON in every detail level, hex bytes of the searchable body and the pcap payload."""
    out = []
    for f in frames:
        out.append({
            "seq": f.seq, "kind": f.kind,
            "compact": f.to_json(), "full": f.to_json("full"), "hex": f.to_json("hex"),
            "compact_hex8": f.to_json("compact", 8), "pdu_hex": f.pdu.hex().upper(), "data_hex": f.data.hex().upper(),
            "payload_hex": (pcapwriter.packet_payload(f) or b"").hex().upper(),
            "mqtt_topic": mqtt_publisher.build_frame_topic("ble-sniffer/testpc", f),
            "mqtt_payload": json.loads(mqtt_publisher.build_payload(f)) if f.kind in ("ble", "xn") else None,
        })
    return out


FILTER_SPECS = [
    {}, {"kind": "ble"}, {"kind": ["xn", "mark"]}, {"kind": "conn"}, {"kind": "BLE"}, {"kind": "foo"},
    {"mac": "112233445566"}, {"mac": "11:22:33:44:55:66"}, {"mac": ["AABBCCDDEEFF", "BBAA99887766"]}, {"mac": "1234"},
    {"aa": "50655A21"}, {"aa": ["8E89BED6"]}, {"aa": "xyz"},
    {"address": "C1C2C3C4C5"}, {"address": "112233"}, {"address": "1234"},
    {"name": "test"}, {"name": "SHO"},
    {"channel": 37}, {"channel": [12, 13]}, {"channel": "37"}, {"channel": True},
    {"rssi_min": -62}, {"rssi_max": -60}, {"rssi_min": -70, "rssi_max": -60}, {"rssi_min": "x"},
    {"crc_ok": True}, {"crc_ok": False}, {"crc_ok": 1},
    {"pdu": "adv_ind"}, {"pdu": ["DATA", "SCAN_REQ"]},
    {"dir": "S->M"}, {"dir": "M->S"}, {"dir": "up"},
    {"hex": "665544332211"}, {"hex": "66??44"}, {"hex": "66??44", "offset": 2}, {"hex": "AABB", "offset": 0},
    {"hex": "7D"}, {"hex": "7D", "offset": 0}, {"hex": "xx"}, {"hex": "123"}, {"offset": 1}, {"hex": "00", "offset": -1},
    {"where": {"pdu": "ADV_IND"}}, {"where": {"ev": "new"}}, {"where": {"ev": "drop", "n": 3}}, {"where": {"evt": 1}},
    {"where": {"conn": True}}, {"where": 5},
    {"label": "connect"}, {"label": "m1"},
    {"bogus": 1}, {"kind": "ble", "crc_ok": True, "channel": [37, 38]},
]


def filter_vectors(frames):
    """Result of every filter spec over a stream: matching seqs or the error text."""
    out = []
    for spec in FILTER_SPECS:
        try:
            flt = compile_filter(spec)
            out.append({"spec": spec, "seqs": [f.seq for f in frames if flt.match(f)]})
        except FilterError as exc:
            out.append({"spec": spec, "error": str(exc)})
    return out


def pcap_vectors(frames, kind, linktype):
    """pcapng and classic pcap bytes of a stream written with fixed timestamps (marks become comments)."""
    result = {}
    for fmt, cls in (("pcapng", pcapwriter.PcapngWriter), ("pcap", pcapwriter.PcapWriter)):
        buf = io.BytesIO()
        writer = cls(buf, linktype)
        comment = None
        for f in frames:
            if f.kind == KIND_MARK:
                comment = pcapwriter._join_comment(comment, f.label)
            elif f.kind == kind:
                writer.write_packet(f.ts_us, pcapwriter.packet_payload(f), comment)
                comment = None
        result[fmt] = buf.getvalue().hex().upper()
    return result


def device_vectors(frames):
    """list_devices answers for several queries after the whole stream."""
    reg = DeviceRegistry()
    for f in frames:
        reg.update(f)
    now_ms = (RX0 + 3_000_000) // 1000
    queries = [{}, {"kind": "ble"}, {"kind": "xn"}, {"min_rssi": -62}, {"seen_within_s": 1.0}, {"sort": "rssi"},
               {"sort": "count"}, {"limit": 1}]
    out = []
    for q in queries:
        args = dict(kind="all", min_rssi=None, seen_within_s=None, sort="last_seen", limit=30)
        args.update(q)
        devices, total = reg.query(now_ms=now_ms, **args)
        out.append({"query": q, "devices": devices, "total": total})
    return {"now_ms": now_ms, "queries": out}


def lru_vector():
    """Registry LRU: limit 3 with five different advertisers; returns the surviving ids."""
    from ble_sniffer_bridge.decoder import DecodeContext
    decoder = Decoder()
    decoder.set_context(DecodeContext(gen=1))
    reg = DeviceRegistry(limit=3)
    for i in range(5):
        pay = bytes([i, 0, 0, 0, 0, 0]) + bytes([2, 1, 6])
        frame = decoder.decode_line(b_line(1000 * (i + 1), 37, -60, 1, adv_hex(0x00, pay)), RX0 + 1000 * i)[0]
        reg.update(frame)
    devices, total = reg.query(limit=10, now_ms=RX0 // 1000)
    return {"limit": 3, "ids": [d["id"] for d in devices], "total": total}


def buffer_vector():
    """Ring buffer scenario: capacity 100, 130 appends, clear, more appends; queries and gap flags."""
    from ble_sniffer_bridge.model import Frame
    buf = FrameBuffer(100)
    for i in range(130):
        buf.append(Frame(kind="mark", ts_us=i, label=str(i)))
    out = {"after130": {"oldest": buf.oldest_seq, "last": buf.last_seq, "len": len(buf),
                        "gap0": buf.has_gap(0), "gap30": buf.has_gap(30), "gap29": buf.has_gap(29),
                        "since125": [f.seq for f in buf.since(125)], "since0_first": buf.since(0, 2)[0].seq,
                        "latest3": [f.seq for f in buf.latest(3)]}}
    buf.clear()
    out["afterClear"] = {"oldest": buf.oldest_seq, "last": buf.last_seq, "len": len(buf), "gap0": buf.has_gap(0)}
    for i in range(3):
        buf.append(Frame(kind="mark", ts_us=i, label=str(i)))
    out["afterMore"] = {"oldest": buf.oldest_seq, "last": buf.last_seq, "gap0": buf.has_gap(0),
                        "gap100": buf.has_gap(100), "since130": [f.seq for f in buf.since(130)]}
    return out


def protocol_vectors():
    """xn297l, ble_pdu and phdr vectors."""
    a1 = bytes([0xC1, 0xC2, 0xC3, 0xC4, 0xC5])
    frames = []
    for addr, payload in ((a1, bytes([0xAD, 0x12, 0x34, 0x80])), (bytes([0x11, 0x22, 0x33]), bytes([1])),
                          (bytes([0xA0, 0xB1, 0xC2, 0xD3]), bytes(range(32)))):
        raw = reference_frame(addr, payload)[3:]
        for plen in (0, len(payload)):
            res = xn297l.decode_frame(raw, len(addr), plen, True)
            frames.append({"raw": raw.hex().upper(), "addr_len": len(addr), "payload_len": plen,
                           "result": None if res is None else {
                               "address_tx": res["address_tx"].hex().upper(), "payload": res["payload"].hex().upper(),
                               "payload_len": res["payload_len"], "crc_rx": res["crc_rx"], "crc_calc": res["crc_calc"],
                               "crc_ok": res["crc_ok"]}})
    channel_texts = ["2,26,80", "0-83", " 1 , 20,30,40-83", "", "1,,2", "a", "-5", "1--3", "101", "5-3", "0-84", "1-100,0",
                     "3,3,3", "2- 4"]
    channels = []
    for text in channel_texts:
        try:
            channels.append({"text": text, "channels": xn297l.parse_channels(text)})
        except ValueError as exc:
            channels.append({"text": text, "error": str(exc)})
    hops = []
    for text in ["37,38,39", "39,37", " 38 ", "37,37", "36", "", "x", "037"]:
        try:
            hops.append({"text": text, "channels": xn297l.parse_adv_hop(text)})
        except ValueError as exc:
            hops.append({"text": text, "error": str(exc)})
    follows = []
    for text in ["AA:BB:CC:DD:EE:FF", "aabbccddeeff,1", "AABBCCDDEEFF, 0", "off", "ALL", "", "AA:BB", "AABBCCDDEEFF,2",
                 "GGBBCCDDEEFF"]:
        try:
            follows.append({"text": text, "value": xn297l.parse_follow(text)})
        except ValueError as exc:
            follows.append({"text": text, "error": str(exc)})
    rssis = []
    for text in ["-70", "0", "-127", "-128", "1", "x", " -5 "]:
        try:
            rssis.append({"text": text, "value": xn297l.parse_rssi(text)})
        except ValueError as exc:
            rssis.append({"text": text, "error": str(exc)})
    adv_packets = []
    for hexdata in [adv_hex(0x40, bytes.fromhex("665544332211") + bytes([2, 1, 6, 5, 9]) + b"Test"),
                    adv_hex(0x01, bytes.fromhex("665544332211AABBCCDDEEFF")), adv_hex(0x4F, bytes(8)), "D6BE898E4002",
                    adv_hex(0x00, bytes.fromhex("665544332211") + bytes([3, 9, 0xC3, 0x28])),
                    adv_hex(0x07, bytes([0x07, 0x01]) + bytes.fromhex("665544332211") + b"\x00")]:
        pdu = ble_pdu.parse_adv_packet(bytes.fromhex(hexdata))
        adv_packets.append({"hex": hexdata, "result": None if pdu is None else {
            "type": pdu.type_name, "tx": pdu.tx_add, "rx": pdu.rx_add, "chsel": pdu.ch_sel, "length": pdu.length,
            "adv": pdu.adv_addr, "target": pdu.target_addr, "name": pdu.name, "connectable": pdu.connectable}})
    describes = []
    for hexdata in [data_hex("50655A21", 0x03, bytes([0x02, 0x13])), data_hex("50655A21", 0x03, b""),
                    data_hex("50655A21", 0x11, b""), data_hex("50655A21", 0x01, bytes([1, 2])),
                    data_hex("50655A21", 0x02, bytes(9)), data_hex("50655A21", 0x00, bytes(2)),
                    data_hex("50655A21", 0x03, bytes([0x63])), "D6BE"]:
        describes.append({"hex": hexdata, "text": ble_pdu.describe_data_pdu(bytes.fromhex(hexdata))})
    phdrs = []
    for ch in (0, 10, 11, 36, 37, 38, 39):
        for rssi, crc, phy, typ in ((-58, True, 0, 0), (-200, False, 1, 2), (30, True, 2, 3)):
            phdrs.append({"ch": ch, "rssi": rssi, "crc": crc, "phy": phy, "type": typ, "hex": ble_phdr.build_phdr(
                ch, rssi, 0x8E89BED6, crc, phy, typ).hex().upper()})
    pseudo = []
    from ble_sniffer_bridge.decoder import DecodeContext
    for ctx in (DecodeContext(gen=1, mode="xn297l", addr_len=5, payload_len=8, scrambled=True, promiscuous=True, rate=1),
                DecodeContext(gen=1, mode="xn297l", addr_len=3, payload_len=0, scrambled=False, raw=True, rate=2)):
        params = {"scrambled": ctx.scrambled, "promiscuous": ctx.promiscuous, "raw": ctx.raw, "addr_len": ctx.addr_len,
                  "payload_len": ctx.payload_len, "rate": ctx.rate}
        pseudo.append({"params": params, "ch": 26, "rssi": -300, "t_us": 5_000_000_123,
                       "hex": xn297l.pseudo_header(params, 26, -300, 5_000_000_123).hex().upper()})
    unwrap = []
    from ble_sniffer_bridge.protocol import TimeUnwrapper
    u = TimeUnwrapper()
    for t in (10, 4294967290, 5, 4294967000, 100, 2_147_483_000, 4_000_000_000, 100):
        unwrap.append({"t": t, "out": u.unwrap(t)})
    return {
        "scramble16": xn297l.scramble_table(16) and [b for b in xn297l.scramble_table(16)],
        "crc": [{"hex": h, "crc": xn297l.crc16_genibus(bytes.fromhex(h))} for h in ("", "313233343536373839", "C1C2C3C4C5AD")],
        "address_on_air": [{"tx": "C1C2C3C4C5", "scrambled": True, "hex": xn297l.address_to_on_air(a1, True).hex().upper()},
                           {"tx": "C1C2C3C4C5", "scrambled": False, "hex": xn297l.address_to_on_air(a1, False).hex().upper()}],
        "decode_frame": frames, "channels": channels, "adv_hops": hops, "follows": follows, "rssis": rssis,
        "adv_packets": adv_packets, "describe_data": describes, "phdr": phdrs, "pseudo_header": pseudo,
        "unwrap": unwrap,
        "rf_channels": [{"ch": c, "rf": ble_phdr.rf_channel(c)} for c in range(40)],
    }


def config_vectors():
    """SnifferConfig merge / effective / commands / decode context."""
    cases = [
        {}, {"mode": "xn297l"}, {"mode": "ble", "adv_channels": "39, 37", "dwell_ms": 0, "rssi_min": -80},
        {"follow": "aa:bb:cc:dd:ee:ff,1"}, {"follow": "off"}, {"only_advertising": True, "follow_scan_rsp": False},
        {"mode": "xn297l", "sync_mode": "address", "address": "c1:c2:c3:c4:c5", "payload_length": 8},
        {"mode": "xn297l", "sync_mode": "address"}, {"mode": "xn297l", "sync_mode": "raw", "sync": "aaaaaa", "raw_length": 100},
        {"mode": "xn297l", "channels": "0-83", "xn_dwell_ms": 100, "rate": "nrf2m", "scrambled": False, "extra_bytes": 3},
        {"mode": "xn297l", "address_length": 4, "payload_length": 20},
        {"mode": "xn297l", "adv_channels": "37"}, {"sync_mode": "raw"}, {"mode": "xx"}, {"foo": 1}, {"dwell_ms": -1},
        {"dwell_ms": True}, {"dwell_ms": 1.5}, {"rssi_min": 5}, {"adv_channels": "40"}, {"follow": "zz"},
        {"mode": "xn297l", "channels": "1,,2"}, {"mode": "xn297l", "rate": "bad"}, {"mode": "xn297l", "address": "12"},
        {"mode": "xn297l", "address": "gg"}, {"mode": "xn297l", "raw_length": 300}, {"mode": "xn297l", "payload_length": 65},
        {"only_advertising": "yes"}, {"mode": "xn297l", "sync_mode": "other"},
    ]
    out = []
    for upd in cases:
        try:
            cfg = sc.merge(sc.SnifferConfig(), upd)
        except sc.ConfigError as exc:
            out.append({"updates": upd, "error": str(exc)})
            continue
        ctx = sc.decode_context(cfg, 7)
        out.append({"updates": upd, "effective": sc.effective(cfg), "commands": sc.build_commands(cfg),
                    "context": {"mode": ctx.mode, "addr_len": ctx.addr_len, "payload_len": ctx.payload_len,
                                "scrambled": ctx.scrambled, "promiscuous": ctx.promiscuous, "raw": ctx.raw,
                                "rate": ctx.rate, "gen": ctx.gen}})
    return out


def tools_vector():
    """tools/list of the Python bridge (name, description, inputSchema)."""
    return [t.to_json() for t in tools.build_tools()]


def mqtt_status_vector():
    """build_status over a sample engine status."""
    status = {"fw": "2.1.0", "link": "connected", "mode": "ble", "running": True, "port": "COM7",
              "follow": {"addr": None, "connected": False}, "buffer": {"last_seq": 9, "count": 9},
              "counters": {"frames": 6, "ble": 6}}
    return {"input": status, "output": mqtt_publisher.build_status(status)}


def main():
    ble_frames, ble_records = run_stream(ble_events())
    xn_frames, xn_records = run_stream(xn_events())
    write("stream-ble.json", {"events": ble_records, "frames": frame_vectors(ble_frames),
                              "filters": filter_vectors(ble_frames), "devices": device_vectors(ble_frames),
                              "pcap": pcap_vectors(ble_frames, "ble", 256)})
    write("stream-xn.json", {"events": xn_records, "frames": frame_vectors(xn_frames),
                             "filters": filter_vectors(xn_frames), "devices": device_vectors(xn_frames),
                             "pcap": pcap_vectors(xn_frames, "xn", 147)})
    write("protocol.json", protocol_vectors())
    write("config.json", config_vectors())
    write("storage.json", {"buffer": buffer_vector(), "lru": lru_vector()})
    write("tools-list.json", tools_vector())
    write("mqtt-status.json", mqtt_status_vector())
    commit = subprocess.run(["git", "-C", CHECKOUT, "rev-parse", "HEAD"], capture_output=True, text=True).stdout.strip()
    write("manifest.json", {"source": "ble-sniffer-bridge", "version": __version__, "commit": commit,
                            "note": "generated by tools/export-vectors.py, do not edit"})


if __name__ == "__main__":
    main()
