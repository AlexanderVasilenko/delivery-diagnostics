# DeliveryDiagnostics

[![CI](https://github.com/AlexanderVasilenko/delivery-diagnostics/actions/workflows/ci.yml/badge.svg)](https://github.com/AlexanderVasilenko/delivery-diagnostics/actions/workflows/ci.yml)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-blue.svg)](LICENSE)

CD → CM log and inventory diagnostics for Sitecore, with optional AI-assisted
triage. An admin on Content Management requests a log tail or a bin/App_Config
inventory; every reachable Content Delivery instance answers over Sitecore's
own event queue — no new infrastructure, no SSH, no agent installed anywhere.

Originally extracted and generalised from an internal admin tool built for a
Sitecore client project, then rewritten to drop every dependency on that
project's content model and fix real gaps in the original (no CSRF
protection, unbounded disk writes, requests firing on every page load). What
ships here has no Sitecore items, no database migration and no NuGet restore
— three source files, compiled with `csc.exe` directly.

## Install
Build with `Build.ps1` (see Rebuild below) against your own Sitecore
assemblies — none are redistributed here. The build produces a `common`
overlay plus one overlay per role (`ContentDelivery`, `ContentManagement`);
copy `common` and the matching role overlay onto each website root.
Standalone gets both role overlays. No SQL, no Sitecore items, no publishing
step.

Both roles must process the same writable Sitecore event queue (`core` by
default). To change the database, set `DeliveryDiagnostics.QueueDatabase` on
both roles via a settings patch. Queue members with database access can read
diagnostic payloads until normal queue cleanup — use only with approved logs.

## Trust model
**Set `DeliveryDiagnostics.SharedSecret` to the same value on every role
(CM and every CD) before relying on this in production.** Without it, any
process with write access to the shared event queue database can trigger a
snapshot on any CD, or forge a reply claiming to be from any instance — the
admin-only gate on the aspx page only guards *that one entry point*, not the
queue itself, which is the actual trust boundary. With the secret set, every
`SnapshotRequest`/`SnapshotReply` is HMAC-signed and a role rejects anything
it can't verify — a half-configured deployment (mismatched or missing
secret on one side) fails visibly (no responses / nothing verifies) rather
than silently falling back to trusting unsigned traffic. The admin page
shows a warning banner when its own role has no secret configured. This
protects *integrity* (can't forge/trigger); it does not add confidentiality
— payloads still pass through the shared database in the clear, so "use
only with approved logs" still applies regardless of the secret.

## Use
Sign in as a Sitecore administrator on CM and visit
`/sitecore/admin/DeliveryDiagnostics.aspx`. Pick a log type, request a log
tail or inventory, then refresh. Each participating CD returns one response
labelled with its instance name, shown as a collapsible card with a red or
green left border depending on whether its snapshot contains an `ERROR` line
— a page with several healthy instances and one bad one is readable at a
glance instead of a wall of identical `<pre>` blocks.

Log reads use the newest `{type}*.txt` by creation time, assume UTF-8 and
take up to the last 8 KiB. Supported log types mirror Sitecore's own log
file categories: `log` (the main Sitecore log), `404`, `Client`, `Crawling`,
`EDS`, `EXM`, `FXM`, `Owin`, `Publishing`, `Search`, `SPE`, `Sitecron`,
`WebDAV`. An unrecognised or missing type falls back to the main log; this
whitelist also keeps a `LogType` value from turning into an arbitrary
file-search pattern. Inventories cover `bin` and `App_Config`, returning
relative DLL/config paths, DLL version and UTC write time, capped at
approximately 8K characters and truncated past that. No response is not
proof of health.

Responses for the same instance/request are deduplicated and held in memory
on the requesting CM for up to ten minutes. Maintain CM session affinity
when using multiple CMs. App restarts or cache eviction discard results.
Requests expire after two minutes.

## AI-assisted triage (optional)
An "Analyze responses with AI" button summarises every currently-displayed
snapshot in a sentence or two — likely root cause, anything that needs
action now, or a plain "this looks fine." Two analyzers ship:

- **Heuristic** (default, always on): free, local, no network. Counts
  `ERROR`/`WARN` lines and groups exception type names by frequency. Zero
  setup.
- **Remote**: calls the real Claude API via a small sidecar in
  [`ai-sidecar/`](ai-sidecar/). Opt in with a settings patch:

  ```xml
  <settings>
    <setting name="DeliveryDiagnostics.Analyzer" value="remote" />
    <setting name="DeliveryDiagnostics.AnalyzerEndpoint" value="http://127.0.0.1:5295/analyze" />
    <setting name="DeliveryDiagnostics.AnalyzerKey" value="<same value as DELIVERYDIAGNOSTICS_ANALYZER_KEY on the sidecar>" />
  </settings>
  ```

  The sidecar refuses every request until `DELIVERYDIAGNOSTICS_ANALYZER_KEY`
  is set on its host — there is no unauthenticated mode. `RemoteAnalyzer`
  sends it as an `X-Analyzer-Key` header, compared in constant time.

The sidecar is a **separate .NET 8 project**, not a feature bolted onto this
one — the official Anthropic SDK targets net8.0 only (verified: `dotnet add
package Anthropic` restores `Anthropic 13.14.0`, net8.0, no older TFM), and
this module's .NET Framework 4.6.2/4.8 process cannot load a net8.0
assembly. [`ai-sidecar/README.md`](ai-sidecar/README.md) has the full
rationale, the exact API shape the module calls, and what's verified versus
not (the sidecar's HTTP routing, auth, rate limiting and loopback-only
default are all tested for real and its build runs in CI; an actual round
trip to the live Claude API is not — no API key lives anywhere in this
repo).

## Rebuild
On Windows with the matching .NET Framework targeting pack, run:

```powershell
Build.ps1 -Kernel <path-to-your-Sitecore.Kernel.dll> -Framework v4.8 -Output <new-directory>
```

Validated end to end against Sitecore 9.0.171219 (with `-Framework v4.6.2`)
and 10.2.1 (with `-Framework v4.8`) reference assemblies; pass the targeting
pack version that matches your host if it differs. Provide your own Sitecore
assemblies — none are distributed here. Remove the page, both hook patches
and the `DeliveryDiagnostics.*` assemblies to uninstall.

## Deployment acceptance
On separate CM and CD roles request a log tail and compare it to the current
CD log. Request a non-default log type (Search or Publishing, say) and
confirm the response is labelled with that type and reads the matching file,
not the main log. Request inventory, verify an expected DLL and refresh
twice. Check that the page is absent on CD and denied to an unauthorised CM
user. Repeat after recycling one CD and with two distinct instance names.
Test Standalone separately. Live queue delivery and ASPX hosting require a
running licensed instance.

## Changelog
- 0.4.0: closed the two trust-boundary gaps found in a security review.
  `SnapshotRequest`/`SnapshotReply` are now HMAC-signed with an opt-in
  shared secret (`DeliveryDiagnostics.SharedSecret`) verified on receipt by
  both roles, so a process with raw write access to the shared event queue
  can no longer trigger snapshots or forge replies without also knowing the
  secret; the admin page warns when its role has no secret configured. The
  `ai-sidecar` now refuses every request until
  `DELIVERYDIAGNOSTICS_ANALYZER_KEY` is set (no unauthenticated mode),
  checks it in constant time, binds to loopback by default instead of
  relying on the operator to pass `--urls`, and rate-limits `/analyze` to
  10 requests/minute. The admin page's CSRF token check also moved off a
  plain `StringComparison.Ordinal` compare onto the same constant-time
  helper. All of this was verified by actually running it — a 5-scenario
  HMAC harness (matching/mismatched/absent secrets, tampered payload), and
  a live run of the hardened sidecar hit with curl (wrong key → 401, no
  key → 401, unconfigured key env var → 503, 12 rapid requests → 429 from
  the 8th once prior test calls are counted) plus the real `RemoteAnalyzer`
  talking to that running sidecar end to end.
- 0.3.0: redesigned the admin page (dark dashboard, collapsible
  per-instance cards, red/green status by whether a snapshot contains an
  `ERROR` line); added optional AI-assisted triage — a free local
  `HeuristicAnalyzer` by default, or `RemoteAnalyzer` calling a new separate
  `ai-sidecar/` project that holds the official Anthropic .NET SDK
  (net8.0-only, confirmed incompatible with this module's net462/net48
  process — that incompatibility is *why* it's a separate project rather
  than a reference added here). `Build.ps1` now also compiles `Analysis.cs`
  into the ContentManagement assembly and references
  `System.Net.Http`/`System.Web.Extensions`. (`HeuristicAnalyzer`'s
  exception-name regex shipped broken in an earlier draft of this release —
  an optional capture group right after a lazy quantifier always matched
  zero-width, so every finding read "(unspecified)" — caught by actually
  running it against sample log text before release, not by review; fixed
  before this release.)
- 0.2.0: restored per-type log selection (`log`, `404`, `Client`,
  `Crawling`, `EDS`, `EXM`, `FXM`, `Owin`, `Publishing`, `Search`, `SPE`,
  `Sitecron`, `WebDAV`) that 0.1.0 had dropped in favour of the main log
  only; the dropdown on the admin page and `SnapshotRequest.LogType` carry
  the choice, validated against a fixed whitelist on the Content Delivery
  side.
- 0.1.0: initial extraction and generalisation from an internal Sitecore
  admin tool — new contracts, new namespace, and a rebuilt admin page with
  no dependency on the original project's content model.
