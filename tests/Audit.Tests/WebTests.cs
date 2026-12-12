using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Audit.Cli;
using Audit.Web;
using Microsoft.AspNetCore.Builder;

namespace Audit.Tests;

public class WebTests
{
    [Fact]
    public async Task The_api_lists_scans_and_returns_the_report_in_each_format()
    {
        await using var site = await Site.StartAsync("""
            using System.Runtime.Serialization.Formatters.Binary;
            class Store { void Save() { new BinaryFormatter(); } }
            """);

        var scans = await site.JsonAsync("/api/scans");
        var id = scans[0].GetProperty("id").GetString();

        var report = await site.JsonAsync($"/api/scans/{id}");
        Assert.Contains(report.GetProperty("findings").EnumerateArray(), f => f.GetProperty("ruleId").GetString() == "NET-SER-001");
        Assert.Equal("Source", report.GetProperty("findings")[0].GetProperty("evidence")[0].GetProperty("confidence").GetString());

        Assert.Contains("NET-SER-001", await site.Client.GetStringAsync($"/api/scans/{id}/report.md"));
        Assert.Contains("NET-SER-001", await site.Client.GetStringAsync($"/api/scans/{id}/report.sarif"));

        var markdown = await site.Client.GetAsync($"/api/scans/{id}/report.md");
        Assert.Equal("attachment", markdown.Content.Headers.ContentDisposition?.DispositionType);
        var formats = await site.JsonAsync("/api/formats");
        Assert.Equal(["md", "sarif"], formats.EnumerateArray().Select(f => f.GetProperty("id").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await site.Client.GetAsync($"/api/scans/{id}/report.exe")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await site.Client.GetAsync("/api/scans/none")).StatusCode);
    }

    [Fact]
    public async Task Only_a_loopback_host_name_and_reading_are_accepted()
    {
        await using var site = await Site.StartAsync("class A { }");

        var elsewhere = new HttpRequestMessage(HttpMethod.Get, "/api/scans") { Headers = { Host = "attacker.example" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Client.SendAsync(elsewhere)).StatusCode);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await site.Client.PostAsync("/api/scans", null)).StatusCode);
    }

    [Fact]
    public async Task A_scan_that_was_not_analyzed_is_refused_rather_than_shown_as_clean()
    {
        await using var site = await Site.StartAsync("class A { }", analyze: false);
        var id = (await site.JsonAsync("/api/scans"))[0].GetProperty("id").GetString();

        var response = await site.Client.GetAsync($"/api/scans/{id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("not been analyzed", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_audit_can_be_started_with_the_key_and_not_without_it()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }");
        using var work = new TempEstate();
        var db = Path.Combine(work.Root, "audit.db"); // Not there yet: the first audit makes it.
        var asked = new TaskCompletionSource<string>();
        await using var app = WebHost.Build(db, 0, audit: (root, _) =>
        {
            asked.SetResult(root);
            return Task.FromResult(new AuditResult("scan-1", false));
        }, key: "secret");
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var body = JsonContent.Create(new { root = estate.Root });

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/audits", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/folders")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Audit-Key", "secret");

        var foreign = new HttpRequestMessage(HttpMethod.Post, "/api/audits") { Content = body, Headers = { { "Origin", "http://attacker.example" } } };
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.SendAsync(foreign)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/audits", new { root = "relative/folder" })).StatusCode);
        Assert.False(asked.Task.IsCompleted);

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/audits", new { root = estate.Root })).StatusCode);
        Assert.Equal(estate.Root, await asked.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        var state = "running";
        for (var i = 0; state == "running" && i < 100; i++, await Task.Delay(20))
            state = JsonDocument.Parse(await client.GetStringAsync("/api/audits")).RootElement.GetProperty("state").GetString()!;
        Assert.Equal("done", state);

        var folders = await client.GetStringAsync($"/api/folders?path={Uri.EscapeDataString(estate.Root)}");
        Assert.Contains("Shop", folders);
    }

    /// <summary>The web host over a scan of one small project, on a free port.</summary>
    sealed class Site : IAsyncDisposable
    {
        TempEstate _estate = null!, _work = null!;
        WebApplication _app = null!;

        public HttpClient Client { get; private set; } = null!;

        public static async Task<Site> StartAsync(string code, bool analyze = true)
        {
            var site = new Site { _estate = new TempEstate().Project("Shop", "v4.8", code), _work = new TempEstate() };
            var db = Path.Combine(site._work.Root, "audit.db");
            string[] arguments = analyze
                ? ["run", site._estate.Root, "--db", db, "--out", Path.Combine(site._work.Root, "out")]
                : ["scan", site._estate.Root, "--db", db];
            Assert.Equal(0, await Commands.Build().Parse(arguments).InvokeAsync());

            site._app = WebHost.Build(db, 0);
            await site._app.StartAsync();
            site.Client = new HttpClient { BaseAddress = new Uri(site._app.Urls.First()) };
            return site;
        }

        public async Task<JsonElement> JsonAsync(string url) =>
            JsonDocument.Parse(await Client.GetStringAsync(url)).RootElement;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync();
            _estate.Dispose();
            _work.Dispose();
        }
    }
}
