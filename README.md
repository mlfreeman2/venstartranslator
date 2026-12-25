# Venstar Translator

## What is this?

Venstar Translator bridges the gap between your existing temperature sensors and Venstar ColorTouch thermostats. If you have temperature data from Home Assistant, Ecowitt weather stations, or any other system with a JSON API, this app lets you feed that data directly to your Venstar thermostat as if they were official Venstar wireless sensors — the **ACC-TSENWIFIPRO** (the part this protocol was reverse-engineered from; discontinued by Venstar in August 2025) or the still-available **ACC-TSENWIFI** that distributors recommend in its place (believed to speak the same wire protocol; the protocol's model field says only `TEMPSENSOR`, with no per-part distinction).

**Which piece of the project family do you need?**

| You have | You want | Use |
|---|---|---|
| Temperature data behind any JSON API | Readings on a Venstar thermostat | **This app** (C#/Docker) |
| Home Assistant entities | Readings on a Venstar thermostat | [venstar-acc-tsenwifi-emulator](https://github.com/mlfreeman2/venstar-acc-tsenwifi-emulator) (HACS integration) |
| Physical Venstar ACC-TSENWIFI(PRO) sensors | Their readings in Home Assistant | [venstar-acc-tsenwifi-listener](https://github.com/mlfreeman2/venstar-acc-tsenwifi-listener) (HACS integration, beta — not yet tested against physical sensors) |
| Curiosity about the wire protocol | Documentation | [PROTOCOL.md](PROTOCOL.md) (duplicated in all three repos) |

**Key Features:**
- Emulate up to 20 Venstar wireless temperature sensors per instance
- Pull temperature data from any JSON API endpoint (Home Assistant, Ecowitt, custom APIs, etc.)
- Web UI for easy sensor configuration and testing
- Support for custom HTTP headers (authentication tokens, API keys)
- Both Fahrenheit and Celsius supported
- Multiple sensor purposes: Outdoor, Remote, Return, Supply
- Optional HTTPS support with custom or auto-generated self-signed certificates
- Optional healthchecks.io integration (SaaS or self-hosted) for broadcast monitoring and alerting
- Built-in problem detection with visual indicators when sensor broadcasts go stale

### Compatible Thermostats

This application emulates one or more **Venstar ACC-TSENWIFI / ACC-TSENWIFIPRO** Wi-Fi temperature sensors. Compatible thermostat models include:

**ColorTouch Series:**
- T7850, T7900, T8850, T8900

**Explorer IAQ Series:**
- T3950-IAQ, T4950-IAQ, T4950-TMS, T4975-IAQ, T4950SCH-IAQ

**Explorer Series:**
- T3700, T3800, T3900, T4700, T4800, T4900, T4900SCH
  - *Note: Requires ACC-VWF2 accessory*

**Explorer Mini Series:**
- T2000, T2050, T2100, T2150

**⚠️ Not Compatible:** Older ColorTouch models (T5800, T5900, T6800, T6900) use a different protocol and are not supported.

## Quick Start

### Prerequisites

- Docker and Docker Compose installed
- Your Docker host **must be on the same VLAN/network** as your Venstar thermostat (UDP broadcast requirement)
- A source for temperature data with a JSON API (Home Assistant, weather station, etc.)

### Installation

1. **Create a directory for your configuration:**

```bash
mkdir -p ~/venstartranslator/data
cd ~/venstartranslator
```

2. **Create a `docker-compose.yml` file:**

```yaml
services:
  venstartranslator:
    container_name: venstartranslator
    image: ghcr.io/mlfreeman2/venstartranslator:main
    restart: unless-stopped
    volumes:
      - "./data:/data"
    environment:
      TZ: "America/New_York"  # Change to your timezone
      SensorFilePath: "/data/sensors.json"
      Kestrel__Endpoints__Http__Url: "http://*:8080"
    network_mode: host  # Required for UDP broadcast
    logging:
      options:
        max-size: "10m"
        max-file: "5"
```

3. **Start the container:**

```bash
docker compose up -d
```

4. **Open the web UI:**

Navigate to `http://your-docker-host-ip:8080` in your browser.

### Optional: Enable HTTPS

To enable HTTPS with an auto-generated self-signed certificate, add the following to your `docker-compose.yml`:

```yaml
environment:
  Kestrel__Endpoints__Https__Url: "https://*:8443"
```

The application will automatically generate a self-signed certificate and save it to `/data/self-signed-cert.pfx`. You can then access the web UI at `https://your-docker-host-ip:8443`.

**Using a custom certificate:**

```yaml
services:
  venstartranslator:
    volumes:
      - "./data:/data"
      - "./certs/mycert.pfx:/certs/mycert.pfx:ro"
    environment:
      Kestrel__Endpoints__Https__Url: "https://*:8443"
      HTTPS_CERTIFICATE_PATH: "/certs/mycert.pfx"
      HTTPS_CERTIFICATE_PASSWORD: "your-password-here"
```

See the full `docker-compose.yml.sample` in the root directory for a complete example.

### Security

The web UI and API are **deliberately unauthenticated** — this is a trusted-LAN tool, expected to live on the same private network segment as your thermostat. If it must be reachable more widely, put a reverse proxy with authentication in front of it. Also note that sensor HTTP headers frequently contain API tokens (e.g. Home Assistant long-lived access tokens); they are stored in plaintext in `sensors.json` and are visible in the web UI, so treat that file — and access to the UI — accordingly.

## Configuration

### Setting Up Your First Sensor

1. **Test your JSONPath query** (recommended):
   - Click "Test JSON Path" in the upper right corner
   - Paste a sample JSON response from your temperature API
   - Test different JSONPath queries until you extract the correct temperature value
   - See [JSONPath Examples](#jsonpath-examples) below for common patterns

2. **Add a new sensor**:
   - Click "Add New Sensor"
   - Fill in the form:
     - **Name**: Display name (max 14 characters, shown on thermostat)
     - **Broadcast Sensor**: Enable broadcasting temperature data to thermostats
     - **Purpose**:
       - `Outdoor` - Broadcasts every 5 minutes (display only, not used for HVAC control)
       - `Remote` - Broadcasts every minute (used for HVAC control)
       - `Return` - Broadcasts every minute (return air monitoring)
       - `Supply` - Broadcasts every minute (supply air monitoring)
     - **Scale**: `F` (Fahrenheit) or `C` (Celsius)
     - **URL**: Your JSON API endpoint
     - **JSONPath**: The path to extract temperature value (e.g., `$.state`)
     - **Ignore SSL Errors**: Enable for self-signed certificates
     - **Headers**: Add authentication if needed (e.g., `Authorization: Bearer YOUR_TOKEN`)

3. **Test the sensor**:
   - Click "Get Temperature" to verify it's pulling the correct value
   - If it fails, check your URL, JSONPath, and headers

4. **Pair with your thermostat**:
   - Click "Send Pairing Packet" for the sensor
   - Walk to your thermostat within 60 seconds
   - Go to thermostat settings and add the new wireless sensor
   - It should appear with the name you configured

### Settings

Click the **Settings** gear icon in the web UI to configure application-wide options.

#### Instance Name

A custom name for this instance, shown in the page header and browser tab. Useful when running multiple instances. Required when a healthchecks.io management API key is configured.

#### Healthchecks.io Integration

Integrates with [healthchecks.io](https://healthchecks.io/) for external monitoring and alerting on sensor broadcast health. Choose one of three modes:

- **None** (default): No healthchecks integration.
- **SaaS (healthchecks.io)**: Uses the hosted healthchecks.io service. No URL configuration needed.
- **Self-Hosted**: For self-hosted healthchecks instances. Enter your instance's base URL (e.g., `http://healthchecks:8000`).

**Management API Key** (optional, available for SaaS and Self-Hosted modes):
When provided, the application fully manages healthchecks.io checks alongside your sensors:
- Automatically creates a check when a sensor is added
- Renames checks when sensor names or instance name change
- Pauses/unpauses checks when sensors are enabled/disabled
- Deletes checks when sensors are removed
- Creates a `_liveness` check for the application itself, pinged every minute; it goes down about 4 minutes after the application stops
- Sets the period and grace time of all these checks on startup and whenever settings are saved, overwriting changes made on healthchecks.io
- Requires an Instance Name to be set, and a read-write API key from the project that holds your checks

**Alert After Consecutive Failures** (1-15, default 3): how many broadcasts in a row must fail before a sensor's check goes down. Data sources sometimes miss a single request, and the thermostat tolerates a few missing packets too. Earlier failures are only recorded in the check's event history, so you can still look for patterns. Set it to 1 to be alerted on every failure. Outdoor sensors broadcast every 5 minutes, so 3 failures take about 15 minutes there.

If you manage the checks yourself (no API key), set their grace time longer than this many broadcasts. Otherwise healthchecks.io marks a check down for being silent before the limit is reached.

**Per-sensor Health Check UUID**: Each sensor has an optional UUID field. When a management API key is configured, UUIDs are auto-populated. Without an API key, you can manually enter UUIDs for checks you've created on healthchecks.io yourself. Either way, the application pings healthchecks.io after each broadcast attempt.

### Health Monitoring

The web UI provides built-in monitoring for sensor broadcast health:

- **Problem Indicators**: An orange pulsing "Problem" badge appears in the Status column after a sensor racks up 5 consecutive failed broadcasts. This mirrors when the thermostat itself would show a sensor error.
- **How long that takes** (5 consecutive failures × the broadcast interval):
  - Outdoor sensors: ~25 minutes (broadcasts every 5 minutes)
  - All other sensor types: ~5 minutes (broadcasts every minute)
- **Details**: Hover over the problem badge to see the last successful broadcast timestamp.
- **Auto-Recovery**: The problem indicator clears automatically when broadcasts resume.
- **Resend Last Packet**: Each sensor has a "Resend Last Packet" button for troubleshooting thermostat connectivity. This resends the exact packet from the last broadcast.
- **Logs**: Full exception details are logged to console/Docker logs. Check with `docker logs venstartranslator`.

When healthchecks.io is configured, a ping is sent after each broadcast attempt, and a check goes down after the configured number of consecutive failures (see [Settings](#settings)), enabling external alerting via email, Slack, or other notification channels.

### Protobuf Listener (diagnostic)

The **Protobuf Listener** page (button in the header, next to "Test JSON Path") is a troubleshooting tool that *receives* on UDP 5001 instead of broadcasting. Click **Start listening** and it binds `0.0.0.0:5001`, then shows every Venstar protobuf datagram that arrives — arrival time, source, decoded command, a temperature/sensor summary, and an expandable field tree alongside the raw hex. It polls for new packets every 30 seconds; the socket is only open while a session is running.

- **Self-receive is the proof it works.** The app's own broadcasts go to `255.255.255.255:5001`; a socket bound on 5001 on the same host receives them. So with any enabled sensor broadcasting, clicking Start shows the app's own `SENSORDATA` packets arriving in bursts of 5 (the 5×-send) — no external hardware required.
- **Save / Import.** Save the current buffer to a `venstar-protobuf-capture/1` JSON file (raw hex plus arrival metadata — source, timestamp — only; no decoded fields), and import such a file to browse it offline — handy for attaching a capture to a GitHub issue. Imports are re-decoded by the current build, so decoder improvements apply retroactively.
- **⚠️ Capture files can contain secrets.** They hold source IPs, sensor names, and SSIDs — and a captured `WIFICONFIG` packet contains the **Wi-Fi password in cleartext** (that's the wire protocol). The UI masks the password on screen, but it is present in the raw hex and in exported files. Treat capture files like logs before sharing them.
- Requires broadcast reachability like the rest of the app (host networking / same broadcast domain; `network_mode: host` in Docker).

### Build version

`GET /api/version` returns `{ "version": "...", "commit": "..." }`, and the same string appears as a muted footer at the bottom of each page and as the first line of the Docker logs (`VenstarTranslator {version} ({commit}) starting`). Include it in issue reports so the exact build is known.

### JSONPath Examples

**New to JSONPath?** The easiest way to get started is to ask an AI:

1. Get a sample JSON response from your API (copy from browser, curl, or Postman)
2. Use one of these prompts with ChatGPT, Claude, or any LLM:

```
I have this JSON response from my temperature sensor API:

[paste your JSON here]

I need a JSONPath query (for Json.NET/Newtonsoft.Json) to extract the temperature value.
The temperature is [describe where it is, e.g., "in the 'state' field" or "in the
array of sensors where name equals 'Living Room'"].

Please provide just the JSONPath query.
```

**Alternative prompt if you're not sure where the temperature is:**
```
I have this JSON response:

[paste your JSON here]

Can you identify which field contains the temperature reading and provide a
JSONPath query (for Json.NET/Newtonsoft.Json) to extract it?
```

3. Test the JSONPath in VenstarTranslator's web UI:
   - Click "Test JSON Path" button (upper right)
   - Paste your full JSON response in the document field
   - Paste the JSONPath query the LLM gave you
   - Click "Test" to verify it extracts the right value

**Common JSONPath patterns you'll encounter:**

| Pattern | What it does | Example |
|---------|--------------|---------|
| `$.state` | Get the "state" field at root level | Simple sensor value |
| `$.data.temperature` | Navigate nested objects | Get temperature from data object |
| `$.sensors[0].temp` | Get first array element | First sensor's temperature |
| `$.sensors[?(@.name=='Living Room')].temp` | Filter array by field value | Find sensor by name |
| `$.common_list[?(@.id=='0x02')].val` | Filter by ID | Ecowitt outdoor sensor |

#### Home Assistant API

Home Assistant REST API returns sensor state in a simple format:

```json
{
  "state": "72.5",
  "attributes": { ... }
}
```

**JSONPath:** `$.state`

**Full Example:**
```json
{
  "Name": "Living Room",
  "Enabled": true,
  "Purpose": "Remote",
  "Scale": "F",
  "URL": "http://homeassistant.local:8123/api/states/sensor.living_room_temperature",
  "JSONPath": "$.state",
  "Headers": [
    {
      "Name": "Authorization",
      "Value": "Bearer YOUR_LONG_LIVED_ACCESS_TOKEN"
    }
  ]
}
```

**Getting a Home Assistant Token:**
1. In Home Assistant, go to your profile (bottom left)
2. Scroll to "Long-Lived Access Tokens"
3. Click "Create Token"
4. Copy the token and use it in the `Authorization` header

#### Ecowitt GW2000/GW1100 Weather Station

Ecowitt stations expose a `/get_livedata_info` endpoint with nested sensor data:

**Outdoor sensor:**
```json
{
  "common_list": [
    { "id": "0x02", "val": "45.7", "unit": "°F" }
  ]
}
```
**JSONPath:** `$.common_list[?(@.id=='0x02')].val`

**Named indoor sensor:**
```json
{
  "ch_aisle": [
    { "channel": "1", "name": "Living Room", "temp": "72.3" }
  ]
}
```
**JSONPath:** `$.ch_aisle[?(@.name=='Living Room')].temp`

**Station onboard sensor:**
```json
{
  "wh25": [
    { "intemp": "68.9", "inhumi": "45" }
  ]
}
```
**JSONPath:** `$.wh25[0].intemp`

### Advanced Configuration

#### Multiple Instances (60+ sensors)

If you need more than 20 sensors, run multiple instances with different `FakeMacPrefix` values:

```yaml
# Instance 1 (sensors 0-19)
environment:
  FakeMacPrefix: "428e0486d8"

# Instance 2 (sensors 20-39) - change last character to "7"
environment:
  FakeMacPrefix: "428e0486d7"

# Instance 3 (sensors 40-59) - change last character to "9"
environment:
  FakeMacPrefix: "428e0486d9"
```

**⚠️ Warning:** Changing `FakeMacPrefix` after pairing will break existing sensor connections. You'll need to re-pair all sensors.

#### Manual sensors.json Configuration

While the web UI is recommended, you can also edit `./data/sensors.json` directly (e.g. for restores from backup or pre-provisioning via configuration management). The application validates and normalizes the file on startup. If validation fails, check the container logs:

```bash
docker logs venstartranslator
```

Notes for hand-editing:
- **Purpose** and **Scale** values are case-sensitive (`Outdoor`, `Remote`, `Return`, `Supply`; `F`, `C`)
- Sensor URLs are fetched with HTTP GET only, with a 10-second timeout
- A regex extracts the first number from the JSONPath result, so values like `"72.5 °F"` still work
- **HealthCheckUuid** is optional; leave it out unless you're wiring up healthchecks.io checks by hand (see [Settings](#settings))

## Troubleshooting

### Thermostat doesn't see sensors

- **Check network mode**: Must use `network_mode: host` in Docker Compose
- **Verify VLAN**: Docker host and thermostat must be on the same broadcast domain
- **Test sensor**: Click "Get Temperature" in web UI to verify data is being fetched
- **Re-pair**: Click "Send Pairing Packet" and add the sensor on the thermostat within 60 seconds

### "Get Temperature" fails

- **Check URL**: Ensure the API endpoint is reachable from the Docker host
- **Verify JSONPath**: Use the "Test JSON Path" tool to validate your query
- **Headers**: Make sure authentication tokens/API keys are correct
- **SSL errors**: Enable "Ignore SSL Errors" for self-signed certificates
- **Timeout**: HTTP requests timeout after 10 seconds. If your API is slow to respond, the request will be cancelled and the sensor will fail to update

### Sensor data not updating

- Check container logs: `docker logs venstartranslator`
- Verify "Broadcast Sensor" is checked for the sensor in the web UI
- Look for orange pulsing "Problem" badge in the Status column - hover over it to see last successful broadcast time
- Check logs for ERROR and WARNING messages with full exception details

## How It Works

1. **Scheduled fetching**: Background jobs query your JSON APIs on a schedule (outdoor sensors every 5 minutes, others every minute)
2. **Temperature extraction**: JSONPath queries extract the temperature value from the JSON response (HTTP requests have a 10-second timeout)
3. **Protocol translation**: Temperature is converted to Venstar's protocol format
4. **UDP broadcast**: Protobuf-encoded packets are broadcast to `255.255.255.255:5001` where Venstar thermostats listen

The thermostat receives these packets exactly as if they came from genuine Venstar wireless sensors.

**Important Notes:**
- **Outdoor sensors** are for display only - the thermostat does **not** use them for HVAC control decisions
- **Remote sensors** are used by the thermostat to control heating/cooling when enabled in thermostat settings
- **Return/Supply sensors** are for monitoring air temperature in ductwork

## Files and Backup

All persistent configuration is stored in the `./data` directory:
- **`sensors.json`**: Sensor configurations (names, URLs, JSONPath queries, UUIDs, etc.)
- **`settings.json`**: Application settings (instance name, healthchecks.io mode, API key, failure threshold and liveness check UUID)

Back up both files to preserve your configuration. The application also creates SQLite databases in the container for internal state, but these are regenerated from the JSON files on startup.



### Other
If you want to manually download Venstar thermostat firmware and poke around like I did, start at 
https://files.skyportlabs.com/ct1_firmware/venstar/firmware.json


