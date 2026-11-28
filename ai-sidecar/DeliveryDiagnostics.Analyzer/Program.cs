using Anthropic;
using Anthropic.Models.Messages;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

const int MaxInputChars = 12000;

app.MapPost("/analyze", async (AnalyzeRequest request) =>
{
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
});

app.Run();

record AnalyzeRequest(string Text);
record AnalyzeResponse(string Summary);
