# DeliveryDiagnostics.Analyzer — the AI sidecar

A small, real ASP.NET Core minimal API (.NET 8) that reads a diagnostic snapshot
(a log tail or a bin/App_Config inventory, the same text `DeliveryDiagnostics`
already fetches from your CD servers) and asks Claude to triage it in a few
sentences: likely root cause, anything that needs action now, or a plain "this
looks fine."

## Why this is a separate project, not a feature of the main module

`DeliveryDiagnostics` itself targets .NET Framework 4.6.2/4.8 — that's what
Sitecore XP 9.0/10.2 on-prem requires, and `DeliveryDiagnostics/Build.ps1`
compiles it with a bare `csc.exe` call, no NuGet, no MSBuild project, no
dependencies at all. The official Anthropic .NET SDK (`dotnet add package
Anthropic`) targets **net8.0 only** — confirmed by actually restoring it
(`Anthropic 13.14.0`, `TargetFramework net8.0`, "compatible with all the
specified frameworks" for net8.0 and nothing older). A net8.0 assembly cannot
load inside a classic .NET Framework process. There is no way to add "AI
analysis" as a few lines inside the existing module — it has to run somewhere
that can actually host the SDK, which means a second, modern process.

So: the legacy module gets a tiny `RemoteAnalyzer` (plain `HttpClient`, zero
new dependencies, already compiles with `csc.exe`) that POSTs the snapshot
text to this sidecar over HTTP and shows back whatever comes out. If the
sidecar isn't running, or `DeliveryDiagnostics.Analyzer` is left on its default
("heuristic"), nothing breaks — see `HeuristicAnalyzer` in the main module,
which does a free, local, no-network summary (error/warn counts, exception
type frequency) and is what ships by default.

## Security

This endpoint holds a live Anthropic API key and will summarize whatever text
it's handed, so as of 0.4.0 it is locked down rather than left to the
deployer's network boundary alone:

- **No unauthenticated mode.** `DELIVERYDIAGNOSTICS_ANALYZER_KEY` must be set
  on the sidecar's host, or every request gets `503`. There is no way to run
  this endpoint open.
- **`X-Analyzer-Key` header, checked in constant time.** `RemoteAnalyzer` on
  the legacy side sends it from the `DeliveryDiagnostics.AnalyzerKey` setting.
  A missing or wrong key gets `401`.
- **Binds to loopback (`127.0.0.1`) by default.** Only if the operator
  explicitly sets `ASPNETCORE_URLS` or passes `--urls` does it listen
  anywhere else — the default is unreachable from the network, not merely
  documented as "should be."
- **Rate-limited to 10 requests/minute** on `/analyze` (fixed window, counts
  every hit including rejected auth attempts, so key-guessing is throttled
  too, not just successful calls) — `429` once exceeded.

None of this replaces network isolation — put it behind the same boundary as
your CM server regardless — but the endpoint no longer depends entirely on
getting that boundary right.

## Verified

- `dotnet add package Anthropic` → real package `Anthropic 13.14.0` restored
  from nuget.org, `net8.0`, no older TFM support.
- This exact `Program.cs` compiles clean against that package (`dotnet build`,
  0 warnings, 0 errors).
- Reflected the installed `Anthropic.dll` to confirm the real call shape in
  13.14.0 differs from older cached examples: `Messages.Create` takes a
  `MessageCreateParams` whose `Messages` list holds `MessageParam`, built from
  `new UserMessageParam(text)` (implicit `string → MessageContentParam`,
  implicit `UserMessageParam → MessageParam`) rather than an object-initializer
  `Role`/`Content` pair — `Role` is an internal `JsonElement` the constructor
  sets for you.
- Ran the hardened sidecar for real and hit every path with curl: no key env
  var set → `503` on every request regardless of header; key set but wrong
  header → `401`; key set and header missing → `401`; key set and header
  correct → reaches the `ANTHROPIC_API_KEY` check and returns its `503`
  cleanly; 12 rapid requests → `429` from request 8 onward in that batch (3
  earlier calls in the same test session already counted against the
  1-minute window — confirms the limiter counts every hit, not just
  successful ones); `curl http://0.0.0.0:...` could not even connect,
  confirming the loopback-only default. Also ran the real `RemoteAnalyzer`
  from the legacy module (via a small reflection harness standing in for
  Sitecore's `Settings.GetSetting`) against this running sidecar and
  confirmed all three paths end to end: correct key reaches the sidecar and
  surfaces its `503`, wrong key surfaces the sidecar's `401`, and no key
  configured client-side fails locally without an HTTP call at all.
- **Not verified:** an actual round trip to the live Claude API — this
  sandbox has no API key, and none is embedded here or should ever be. Get one
  from the Anthropic Console and set it as an environment variable before
  running.

## Run it

```bash
cd ai-sidecar/DeliveryDiagnostics.Analyzer
export ANTHROPIC_API_KEY=sk-ant-...                      # never commit this
export DELIVERYDIAGNOSTICS_ANALYZER_KEY=$(openssl rand -hex 32)   # generate your own; share only with the CM(s) calling this
dotnet run
```

No `--urls` needed for local loopback use — that's the default now. Pass
`--urls http://0.0.0.0:5295` (or set `ASPNETCORE_URLS`) only if you have a
real reason to bind beyond loopback, and put a reverse proxy / firewall rule
in front of it if you do.

Then point the legacy module at it:

```xml
<!-- App_Config/Include/DeliveryDiagnostics/ContentManagement.config, or a
     settings patch of your own -->
<settings>
  <setting name="DeliveryDiagnostics.Analyzer" value="remote" />
  <setting name="DeliveryDiagnostics.AnalyzerEndpoint" value="http://127.0.0.1:5295/analyze" />
  <setting name="DeliveryDiagnostics.AnalyzerKey" value="<same value as DELIVERYDIAGNOSTICS_ANALYZER_KEY above>" />
</settings>
```

Leave `DeliveryDiagnostics.Analyzer` unset (or `heuristic`) to skip all of this
and use the free local analyzer only.

## Request / response

```
POST /analyze
X-Analyzer-Key: <shared key>
{ "text": "<snapshot text, capped at 12000 chars server-side>" }

200 { "summary": "..." }
400 { "error": "text is required" }
401                              — missing or wrong X-Analyzer-Key
429                              — more than 10 requests/minute
503 "DELIVERYDIAGNOSTICS_ANALYZER_KEY is not configured on the sidecar host — refusing all requests until it is set."
503 "ANTHROPIC_API_KEY is not configured on the sidecar host."
```

## Deploying it for real

Still put it behind the same network boundary as your CM server — the
defaults above make it safe-by-default, not internet-safe. Decide your own
retention policy for what gets sent to a third-party API: log content can
contain customer data, request paths, internal hostnames, or stack traces
with more detail than you want to leave an organization's boundary. Nothing
here enforces redaction; that's a decision for whoever operates it. Rotate
`DELIVERYDIAGNOSTICS_ANALYZER_KEY` the same way you'd rotate any shared
secret, and update the matching `DeliveryDiagnostics.AnalyzerKey` setting on
every CM when you do.
