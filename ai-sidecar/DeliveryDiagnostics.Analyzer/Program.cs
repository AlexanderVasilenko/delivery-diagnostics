using System.Security.Cryptography;
using System.Text;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("analyze", limiterOptions =>
    {
        limiterOptions.PermitLimit = 10;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueLimit = 0;
    });
});

var app = builder.Build();
app.UseRateLimiter();

// Bind to loopback only unless the operator explicitly configured a different
// address (ASPNETCORE_URLS env var or --urls on the command line). This is a
// secrets-bearing endpoint; it should default to unreachable-from-the-network,
// not rely on every deployment remembering to pass --urls themselves.
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
{
    app.Urls.Add("http://127.0.0.1:5295");
}

const int MaxInputChars = 12000;

var analyzerKey = Environment.GetEnvironmentVariable("DELIVERYDIAGNOSTICS_ANALYZER_KEY");

app.MapPost("/analyze", async (HttpRequest httpRequest, AnalyzeRequest request) =>
{
    if (string.IsNullOrEmpty(analyzerKey))
    {
        return Results.Problem(
            "DELIVERYDIAGNOSTICS_ANALYZER_KEY is not configured on the sidecar host — refusing all requests until it is set.",
            statusCode: 503);
    }

    string presentedKey = httpRequest.Headers["X-Analyzer-Key"].ToString();
    if (!FixedTimeEquals(presentedKey, analyzerKey))
    {
        return Results.Unauthorized();
    }

    if (string.IsNullOrWhiteSpace(request.Text))
    {
        return Results.BadRequest(new { error = "text is required" });
    }

    var apiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
    if (string.IsNullOrEmpty(apiKey))
    {
        return Results.Problem("ANTHROPIC_API_KEY is not configured on the sidecar host.", statusCode: 503);
    }

    var text = request.Text.Length > MaxInputChars ? request.Text[..MaxInputChars] : request.Text;

    AnthropicClient client = new() { ApiKey = apiKey };

    var response = await client.Messages.Create(new MessageCreateParams
    {
        Model = Model.ClaudeOpus4_8,
        MaxTokens = 512,
        System = "You triage Sitecore Content Delivery diagnostic snapshots (a log tail or a bin/App_Config inventory) "
            + "for an on-call administrator. In 3-5 sentences: name the most likely root cause if the snapshot shows "
            + "errors, flag anything that needs immediate action, and say plainly if nothing looks wrong. No preamble.",
        Messages = [new UserMessageParam(text)],
    });

    var summary = response.Content
        .Select(b => b.Value)
        .OfType<TextBlock>()
        .FirstOrDefault()?.Text ?? "(no analysis text returned)";

    return Results.Ok(new AnalyzeResponse(summary));
}).RequireRateLimiting("analyze");

app.Run();

static bool FixedTimeEquals(string a, string b)
{
    var left = Encoding.UTF8.GetBytes(a ?? string.Empty);
    var right = Encoding.UTF8.GetBytes(b ?? string.Empty);
    if (left.Length != right.Length) return false;
    return CryptographicOperations.FixedTimeEquals(left, right);
}

record AnalyzeRequest(string Text);
record AnalyzeResponse(string Summary);
