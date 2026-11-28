<%@ Page Language="C#" Inherits="Sitecore.sitecore.admin.AdminPage" EnableSessionState="True" %>
<%@ Import Namespace="DeliveryDiagnostics" %>
<%@ Import Namespace="System.Collections.Generic" %>
<script runat="server">
protected override void OnInit(EventArgs e)
{
    CheckSecurity(true);
    if (!Sitecore.Context.User.IsAdministrator) throw new HttpException(403, "Administrator required");
    Response.Cache.SetCacheability(HttpCacheability.NoCache);
    Response.Cache.SetNoStore();
    ViewStateUserKey = Session.SessionID;
    base.OnInit(e);
}

protected void Capture(object sender, EventArgs args)
{
    if (Session["DD.Token"] == null || !Transport.FixedTimeEquals(Request.Form["token"], Session["DD.Token"] as string))
        throw new HttpException(403, "Invalid token");

    System.Web.UI.WebControls.Button button = (System.Web.UI.WebControls.Button)sender;

    if (button.CommandArgument == "analyze")
    {
        IDictionary<string, string> results = CurrentResults();
        if (results != null && results.Count > 0)
        {
            IDiagnosticsAnalyzer analyzer = AnalyzerFactory.Create();
            Dictionary<string, string> analysis = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> entry in results)
            {
                analysis[entry.Key] = analyzer.Analyze(entry.Value);
            }
            Session["DD.Analysis"] = analysis;
        }
    }
    else
    {
        string logType = button.CommandArgument == "log" ? ddlLogType.SelectedValue : null;
        Session["DD.Request"] = ManagementHook.Request(button.CommandArgument, logType);
        Session["DD.Analysis"] = null;
    }

    Response.Redirect(Request.Path, false);
    Context.ApplicationInstance.CompleteRequest();
}

protected override void OnPreRender(EventArgs e)
{
    if (Session["DD.Token"] == null) Session["DD.Token"] = Guid.NewGuid().ToString("N");
    base.OnPreRender(e);
}

protected IDictionary<string, string> CurrentResults()
{
    if (!(Session["DD.Request"] is Guid)) return null;
    Guid id = (Guid)Session["DD.Request"];
    return ManagementHook.Results(id);
}

protected Dictionary<string, string> CurrentAnalysis()
{
    return Session["DD.Analysis"] as Dictionary<string, string>;
}

protected static bool LooksUnhealthy(string text)
{
    return text != null && text.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0;
}

protected static bool SharedSecretConfigured()
{
    return !String.IsNullOrEmpty(Sitecore.Configuration.Settings.GetSetting("DeliveryDiagnostics.SharedSecret"));
}
</script>
<!doctype html>
<html lang="en">
<head>
<title>Delivery Diagnostics</title>
<style>
  * { box-sizing: border-box; }
  body {
    margin: 0; padding: 2.5rem 1.5rem 4rem;
    background: #11161b; color: #dde2e4;
    font-family: -apple-system, "Segoe UI", Helvetica, Arial, sans-serif;
    line-height: 1.5;
  }
  .page { max-width: 880px; margin: 0 auto; }
  h1 {
    font-size: 1.4rem; margin: 0 0 0.3rem; font-weight: 600;
  }
  p.lede { color: #8a959b; margin: 0 0 2rem; font-size: 0.92rem; }
  .panel {
    background: #171f26; border: 1px solid #263038; border-radius: 10px;
    padding: 1.1rem 1.3rem; margin-bottom: 1.6rem;
  }
  .panel h2 {
    font-size: 0.72rem; letter-spacing: 0.08em; text-transform: uppercase;
    color: #8a959b; margin: 0 0 0.9rem; font-weight: 600;
  }
  .toolbar { display: flex; flex-wrap: wrap; gap: 0.6rem; align-items: center; }
  select, button, input[type=submit] {
    font-family: inherit; font-size: 0.86rem;
  }
  select {
    background: #0e1317; color: #dde2e4; border: 1px solid #2d3842;
    border-radius: 6px; padding: 0.45rem 0.6rem;
  }
  button, input[type=submit] {
    background: #27343d; color: #dde2e4; border: 1px solid #39474f;
    border-radius: 6px; padding: 0.45rem 0.9rem; cursor: pointer;
  }
  button:hover, input[type=submit]:hover { background: #324049; }
  .ai-btn { background: #2f4a3f; border-color: #3d6350; }
  .ai-btn:hover { background: #395a4b; }
  .status-line {
    font-size: 0.82rem; color: #8a959b; margin: 1.6rem 0 0.9rem;
    display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 0.5rem;
  }
  .status-line a { color: #7fb8c2; text-decoration: none; }
  .status-line a:hover { text-decoration: underline; }
  .card {
    border: 1px solid #263038; border-left-width: 4px; border-radius: 8px;
    background: #171f26; margin-bottom: 1rem; overflow: hidden;
  }
  .card.unhealthy { border-left-color: #c0463a; }
  .card.healthy { border-left-color: #4b6b3d; }
  .card summary {
    cursor: pointer; list-style: none; padding: 0.8rem 1.1rem;
    display: flex; align-items: center; gap: 0.7rem; font-size: 0.92rem;
  }
  .card summary::-webkit-details-marker { display: none; }
  .card summary .name { font-weight: 600; }
  .pill {
    font-family: ui-monospace, Consolas, monospace; font-size: 0.68rem;
    letter-spacing: 0.04em; text-transform: uppercase; font-weight: 700;
    padding: 0.18rem 0.5rem; border-radius: 999px; margin-left: auto;
  }
  .pill.unhealthy { background: rgba(192,70,58,0.18); color: #e2847a; }
  .pill.healthy { background: rgba(75,107,61,0.18); color: #98c386; }
  .card pre {
    margin: 0; padding: 0.9rem 1.1rem; max-height: 320px; overflow: auto;
    background: #0e1317; font-family: ui-monospace, Consolas, monospace;
    font-size: 0.78rem; line-height: 1.6; border-top: 1px solid #263038;
    white-space: pre-wrap; word-break: break-word;
  }
  .analysis {
    margin: 0; padding: 0.8rem 1.1rem; background: #142019;
    border-top: 1px solid #263038; font-size: 0.85rem; color: #c7d6cb;
  }
  .analysis .label {
    font-family: ui-monospace, Consolas, monospace; font-size: 0.68rem;
    letter-spacing: 0.06em; text-transform: uppercase; color: #7faa84;
    display: block; margin-bottom: 0.35rem;
  }
  .empty { color: #8a959b; font-size: 0.9rem; padding: 0.5rem 0; }
  .warn-banner {
    background: #2a2311; border: 1px solid #6b5518; border-radius: 8px;
    padding: 0.8rem 1.1rem; margin-bottom: 1.4rem; font-size: 0.85rem; color: #e3c77e;
  }
  .warn-banner code { font-family: ui-monospace, Consolas, monospace; }
</style>
</head>
<body>
<div class="page">
  <h1>Delivery Diagnostics</h1>
  <p class="lede">Pull a log tail or a bin/App_Config inventory from every reachable Content Delivery instance.</p>

  <% if (!SharedSecretConfigured()) { %>
  <div class="warn-banner">
    &#9888; <code>DeliveryDiagnostics.SharedSecret</code> is not configured on this role. Requests and replies
    travelling over the shared event queue are not authenticated — anyone with write access to that database
    can forge a reply or trigger a snapshot on any CD. Set the same secret on every role to require signed,
    verified traffic. See the README's "Trust model" section.
  </div>
  <% } %>

  <div class="panel">
    <h2>Request</h2>
    <form runat="server" class="toolbar">
      <input type="hidden" name="token" value="<%: Session["DD.Token"] %>" />
      <asp:DropDownList runat="server" ID="ddlLogType">
        <asp:ListItem Text="Main (log)" Value="log" />
        <asp:ListItem Text="404" Value="404" />
        <asp:ListItem Text="Client" Value="Client" />
        <asp:ListItem Text="Crawling" Value="Crawling" />
        <asp:ListItem Text="EDS" Value="EDS" />
        <asp:ListItem Text="EXM" Value="EXM" />
        <asp:ListItem Text="FXM" Value="FXM" />
        <asp:ListItem Text="Owin" Value="Owin" />
        <asp:ListItem Text="Publishing" Value="Publishing" />
        <asp:ListItem Text="Search" Value="Search" />
        <asp:ListItem Text="SPE" Value="SPE" />
        <asp:ListItem Text="Sitecron" Value="Sitecron" />
        <asp:ListItem Text="WebDAV" Value="WebDAV" />
      </asp:DropDownList>
      <asp:Button runat="server" Text="Request log tail" CommandArgument="log" OnClick="Capture" />
      <asp:Button runat="server" Text="Request DLL and config inventory" CommandArgument="inventory" OnClick="Capture" />
      <asp:Button runat="server" CssClass="ai-btn" Text="Analyze responses with AI" CommandArgument="analyze" OnClick="Capture" />
    </form>
  </div>

<% IDictionary<string, string> results = CurrentResults(); %>
<% if (results == null && !(Session["DD.Request"] is Guid)) { %>
  <p class="empty">No request yet this session. Pick a log type and click a button above.</p>
<% } else { %>
  <% Guid id = (Guid)Session["DD.Request"]; %>
  <div class="status-line">
    <span>Request <code><%: id %></code></span>
    <a href="DeliveryDiagnostics.aspx">Refresh responses</a>
  </div>
  <% if (results == null) { %>
    <p class="empty">Results expired or unavailable on this CM. Request expires after 2 minutes; results are kept for 10.</p>
  <% } else if (results.Count == 0) { %>
    <p class="empty">Awaiting CD responses&#8230;</p>
  <% } else {
       Dictionary<string, string> analysis = CurrentAnalysis();
       foreach (KeyValuePair<string, string> entry in results) {
         bool unhealthy = LooksUnhealthy(entry.Value);
         string cls = unhealthy ? "unhealthy" : "healthy";
         string analysisText = null;
         if (analysis != null) analysis.TryGetValue(entry.Key, out analysisText);
  %>
  <details class="card <%: cls %>" open="open">
    <summary>
      <span class="name"><%: entry.Key %></span>
      <span class="pill <%: cls %>"><%: unhealthy ? "has errors" : "ok" %></span>
    </summary>
    <pre><%: entry.Value %></pre>
    <% if (!String.IsNullOrEmpty(analysisText)) { %>
    <p class="analysis"><span class="label">AI analysis</span><%: analysisText %></p>
    <% } %>
  </details>
  <% } } } %>
</div>
</body>
</html>
