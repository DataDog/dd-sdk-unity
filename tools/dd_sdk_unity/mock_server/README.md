# Debugging Mock Server for Datadog RUM SDKs

This is (still under construction) a helper HTTP server that logs requests to Datadog RUM endpoints. Depending on the endpoint, requests can then be parsed into properties that are more easily inspected in the built in web interface at `/inspect`. The server can also be used to retrieve a JSON representation of all requests using the `/inspect_requests` endpoint. This makes it usable as both a debug tool and a logging mock server for integration tests.

# Using

Install the shared Python tooling from the repository root:

```bash
python3 -m venv .venv
source .venv/bin/activate
python -m pip install --editable .
```

You can then run:

```bash
python -m dd_sdk_unity.mock_server
```

Alternatively, use uv:

```bash
uv sync
source .venv/bin/activate
python -m dd_sdk_unity.mock_server
```

**Note**: the server will bind to your private IP address on either the 10.x.x.x subnet or 192.168.x.x subnet by default, so it will be reachable by any device on your local network. If you only need to use machine local communication, run the server with the `--prefer-localhost` flag, which will bind only to 127.0.0.1

## Capturing request evidence

Set `DD_UNITY_CAPTURE_DIRECTORY` to an absolute local path before starting the server:

```bash
DD_UNITY_CAPTURE_DIRECTORY=/absolute/path/to/capture/requests python -m dd_sdk_unity.mock_server
```

Capture is disabled when the variable is unset or empty. Each generic GET or POST
request gets a new numbered directory; health checks, inspection and control routes
are excluded. Numbering continues across server restarts and `/reset` leaves the
journal intact.

Each directory contains:

- `body.bin`: the exact request body bytes received by Flask, saved before inspection parsing.
- `request.json`: sequence, UTC timestamp, method, path/query, headers, encoding,
  byte count and SHA-256. The query is also retained as base64.
- `response.json`: completion timestamp, elapsed time and response status. For an
  exception propagated to the debug server, status 500 is identified as
  `unhandled_exception` rather than an observed Flask response.
- `decoded.txt` and, for RUM, `events.json` when decoding succeeds. RUM accepts JSON
  arrays or newline-delimited objects; gzip and deflate bodies are supported.
- `decoding.json`: success or the failed decoding stage and error. Parsing failure
  does not remove the original bytes; normal inspection may still return an error.

The journal preserves body bytes, including binary attachments, without redacting
payloads or headers. Use test credentials. HTTP transfer framing and original
header casing/duplicate boundaries may already have been normalized by the WSGI
server; this is not a network packet capture. A directory without response or
decoding metadata indicates an interrupted or incomplete capture. Journal files
remain local and are not uploaded automatically.
