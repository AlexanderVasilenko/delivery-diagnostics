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
- Ran it locally and hit `POST /analyze` with no body (`400 text is required`)
  and with a body but no `ANTHROPIC_API_KEY` set (`503` with a clear message).
  Both work as written.
- **Not verified:** an actual round trip to the live Claude API — this
  sandbox has no API key, and none is embedded here or should ever be. Get one
  from the Anthropic Console and set it as an environment variable before
  running.

## Run it

```bash
cd ai-sidecar/DeliveryDiagnostics.Analyzer
export ANTHROPIC_API_KEY=sk-ant-...      # never commit this
dotnet run --urls http://127.0.0.1:5295
```

Then point the legacy module at it:

```xml
<!-- App_Config/Include/DeliveryDiagnostics/ContentManagement.config, or a
     settings patch of your own -->
<settings>
  <setting name="DeliveryDiagnostics.Analyzer" value="remote" />
  <setting name="DeliveryDiagnostics.AnalyzerEndpoint" value="http://127.0.0.1:5295/analyze" />
</settings>
```

Leave `DeliveryDiagnostics.Analyzer` unset (or `heuristic`) to skip all of this
and use the free local analyzer only.

## Request / response

```
POST /analyze
{ "text": "<snapshot text, capped at 12000 chars server-side>" }

200 { "summary": "..." }
400 { "error": "text is required" }
503 "ANTHROPIC_API_KEY is not configured on the sidecar host."
```

## Deploying it for real

This is a demo-grade single endpoint, not a hardened service. Before pointing
a production `DeliveryDiagnostics` at it: put it behind the same network
boundary as your CM server (it should not be internet-reachable — it holds an
Anthropic API key and will summarize whatever log content it's given), add
authentication between the legacy module and the sidecar if they don't already
share a trusted network, and decide your own retention policy for what gets
sent to a third-party API — log content can contain customer data, request
paths, internal hostnames, or stack traces with more detail than you want to
leave an organization's boundary. Nothing here enforces redaction; that's a
decision for whoever operates it.
