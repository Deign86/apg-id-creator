// The page under test, on one port:
//
//   /            the built page (IDMAKER_SITE, or ../dist), with the headers vercel.json gives it, its content policy included
//   /fake?url=   the desktop tests' pretend Firebase (FakeFirebase.cs). support/app.ts sends every request for
//                googleapis.com here, so no test reaches the real register
//   /reset       POST: an empty register. Every test begins with it
//   /register    what is in the register, as JSON; POST /register puts an issued ID there, as if from another computer

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IdMaker.Core;
using IdMaker.Tests;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

// "No network", as these tests say it: support/app.ts makes such a request fail.
const int NoNetwork = 599;
var web = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
var site = Path.GetFullPath(Environment.GetEnvironmentVariable("IDMAKER_SITE") ?? Path.Combine(web, "dist"));
if (!File.Exists(Path.Combine(site, "index.html"))) throw new DirectoryNotFoundException($"No page at {site}. Build it first: npm run build.");

var headers = JsonNode.Parse(File.ReadAllText(Path.Combine(web, "vercel.json")))!["headers"]!.AsArray()
    .Select(h => (Where: new Regex($"^{h!["source"]}$"), Sets: h["headers"]!.AsArray().Select(s => (Key: s!["key"]!.ToString(), Value: s["value"]!.ToString())).ToList()))
    .ToList();
var firebase = new FakeFirebase();
var client = new HttpClient(firebase.Http);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = web });
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();

app.Use(async (context, next) =>
{
    foreach (var (where, sets) in headers)
    {
        if (!where.IsMatch(context.Request.Path.Value ?? "")) continue;
        foreach (var (key, value) in sets) context.Response.Headers[key] = value;
    }
    await next();
});

var types = new FileExtensionContentTypeProvider { Mappings = { [".dat"] = "application/octet-stream", [".mjs"] = "text/javascript", [".onnx"] = "application/octet-stream", [".wasm"] = "application/wasm" } };
var files = new PhysicalFileProvider(site);
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
app.UseStaticFiles(new StaticFileOptions { FileProvider = files, ContentTypeProvider = types });

app.Map("/fake", async (HttpContext context, string url) =>
{
    var asked = new HttpRequestMessage(new HttpMethod(context.Request.Method), url);
    if (context.Request.Headers.Authorization.ToString() is { Length: > 0 } who) asked.Headers.TryAddWithoutValidation("Authorization", who);
    if (context.Request.Method == "POST") asked.Content = new StringContent(await new StreamReader(context.Request.Body).ReadToEndAsync());
    try
    {
        using var answer = await client.SendAsync(asked);
        context.Response.StatusCode = (int)answer.StatusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(await answer.Content.ReadAsStringAsync());
    }
    catch (HttpRequestException) { context.Response.StatusCode = NoNetwork; }
});
app.MapPost("/reset", () => { firebase = new FakeFirebase(); client = new HttpClient(firebase.Http); });
app.MapPost("/offline", (bool on) => { firebase.Offline = on; });
app.MapGet("/register", () => firebase.Docs.Keys.Select(path => firebase.Get(path)));
app.MapPost("/register", (RegisterEntry issued) => firebase.Put(issued));

app.Run();

