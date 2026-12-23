# Home Assistant

The sniffer can show up in Home Assistant (HA) by itself and, if you allow it, be operated from there. It uses the MQTT
integration of HA ("MQTT discovery"), so you need an MQTT broker that both HA and this application use, and HA 2024.11
or newer. Nothing else is installed on either side.

Everything below is configured in the `[mqtt]` section of `config.toml` or on the Settings page (Settings > MQTT > Broker and
Settings > MQTT > Home Assistant); changes apply at once, without a restart. The keys are listed in [config.md](config.md).

## Set up

1. Set up MQTT as usual (Settings > MQTT > Broker: broker, user, password, "Publish to MQTT").
2. Leave "Show in Home Assistant" (`ha_discovery`) switched on (it is by default).
3. In HA, open Settings, Devices and services: the device **BLE Sniffer `<topic id>`** appears (the topic id is the computer
   name unless you set `id`). If your HA uses another discovery prefix than `homeassistant`, set `ha_discovery_prefix` to it.

The settings page:

![Settings > MQTT > Home Assistant](images/settings-home-assistant.png)

## What appears

One device with a few slow sensors. Single radio frames are never entities (dozens per second would fill the HA database).

| Entity | Kind | Meaning |
|---|---|---|
| Dongle connected | binary sensor (connectivity) | the dongle's serial link is up |
| Mode | sensor | `ble` or `xn297l` |
| Frames per second | sensor | frames received in the last seconds |
| CRC errors | sensor (diagnostic) | frames with a bad checksum since the start (counter) |
| Followed device | sensor | address of the followed BLE device, or `none` |
| App version | sensor (diagnostic) | version of ble-sniffer-studio |
| Capturing, Recording | binary sensors (running) | only while control is off |
| Capture, Recording (switches) and Recording name (text) | switch / text | only while control is on |

The entities become "unavailable" when the application exits or loses the broker (retained `availability` topic and last will)
and available again when it is back. If MQTT is switched off completely, the entities stay and stay unavailable: nothing can
be removed without a connection.

### Several dongles

With two or more `[[sniffer.dongle]]` entries the device additionally gets, per dongle id, *Dongle `<id>` connected / mode /
frames per second / CRC errors / followed device* and *capturing* (control off) or *capture* switch (control on). The total
entities *All dongles connected*, *Frames per second* and *CRC errors* (sums), *Capturing / Capture* (any dongle)
and *Recording* stay; the single *Mode* and *Followed device* entities are replaced by the per-dongle ones. Per-dongle
entities other than "connected" are unavailable while that dongle's link is down (`<base>/dongles/<id>/availability`).
Adding or removing a dongle needs a restart of the application anyway; the entity set follows it (see "Removal").

### How often values change

HA stores a database row for every change, so the application is careful:

- discrete values (connected, mode, capturing, recording, followed device) are sent when they change, at most once per second;
- frames per second and CRC errors are sent at most every `ha_state_interval_s` seconds (default 10, 5 to 3600), and only if
  the state differs from the last message. A message sent because of a discrete change repeats the older numbers.

All entities read one retained JSON message on `<base>/ha/state`, for example
`{"connected":true,"mode":"ble","capturing":true,"recording":false,"recording_name":"","fps":42,"crc_errors":17,"following":"none","version":"0.5.2"}`
(with several dongles a `dongles` object with the same values per dongle id, and no `mode` / `following` at the top).

## Control (off by default)

Switch on "Allow control from Home Assistant" (`ha_control = true`) to get the switches **Capture** and **Recording** and the
text **Recording name** instead of the read-only sensors. With several dongles each dongle also gets its own capture switch;
the recording switch records all dongles into one pcapng file.

**Warning: anybody who can publish to the command topics of your broker can then start and stop the capture and create
recording files on this PC.** Protect the broker: a user with a password for HA and one for this application, and access rules
(ACL) that only let the HA user write to `<prefix>/<id>/ha/+/set`, `<prefix>/<id>/ha/+/+/set` and let the sniffer user write
to `<discovery prefix>/device/#`, `<prefix>/#`. With control on but discovery off the commands work, but no entity and no state exist in Home Assistant (only `<base>/ha/result` answers); use this only if you write the MQTT entities yourself. Without control the application subscribes to no command topic at all (it
only listens to the HA birth message `<discovery prefix>/status`).

What the switches do:

- **Capture** ON / OFF = the `start` / `stop` tool (all dongles, or one with the per-dongle switch).
- **Recording** ON starts a pcapng recording of what is captured (an error result if nothing is captured or a recording runs),
  OFF finishes it. The file goes to the recordings folder like every other recording.
- **Recording name**: the name for the next recording, empty = `ha-<UTC date>-<time>`. It is kept in memory only and used
  once. Only letters, digits, `.`, `_`, `-` (at most 64, not starting with a dot) are accepted, so a name can never point outside
  the recordings folder. The file name gets a time stamp appended, as for every recording.

Commands are checked strictly and anything else is dropped (counted in `status.mqtt.ha.rejected`, one warning per minute in
the log): the payload must be exactly `ON` or `OFF` (upper case, no spaces, at most 80 bytes, UTF-8); a message with the *retain*
flag is ignored, so a command that was left on the broker never operates the dongle after a restart; commands are queued
(8 at most, the rest is dropped), executed one at a time at least 0.5 s apart, and each has a 10 s time limit. After each
command the result is published (not retained) on `<base>/ha/result`, e.g. `{"command":"capture","ok":true}` or
`{"command":"record","ok":false,"error":"..."}`, and the state at once.

## Removal and restart behaviour

- The device is **removed from HA** (an empty retained message on its config topic) when you switch "Show in Home Assistant" off,
  or change the topic `id`, the `prefix` or the discovery prefix, also after editing the file and restarting. The application
  remembers what it published in `ha-discovery.json` in its data directory (next to `config.toml`).
- Switching control on or off, or changing the dongle list, replaces the entity set: the device is cleared and published again.
- **Quitting the application removes nothing**; the entities turn "unavailable".
- After HA restarts (its birth message on `<discovery prefix>/status`) and after the application reconnected to the broker,
  discovery and state are published again, so entities come back without restarting anything.
- Unique ids are derived from the topic prefix and id only (for example `ble_sniffer_pc1_fps`), so they are the same after every
  restart and different for two PCs running the application (give them different `id` values).
- If you moved to another broker, delete the old device in HA by hand.

## Troubleshooting

- *MQTT works but Home Assistant discovery fails* (for example the broker refuses writes to the discovery prefix): the application logs a warning and carries on without the entities; set `ha_discovery = false` to stop trying.
- *No device appears*: check that MQTT is on and connected (Settings, MQTT), that the discovery prefix matches the HA setting,
  and that the broker user may publish to `<discovery prefix>/#`.
- *Entities are unavailable*: the application is not running or not connected to the broker.
- *Switches do nothing*: control must be on; the broker user of HA must be allowed to publish `<prefix>/<id>/ha/...`, the one of
  the application to subscribe to it. `status.mqtt.ha` shows executed and rejected commands, `<base>/ha/result` the outcome.
