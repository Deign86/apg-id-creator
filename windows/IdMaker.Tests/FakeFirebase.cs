// Stand-ins for the shared register's services, so no test ever calls the
// real project: an HTTP handler that answers from a function, a keeper that
// wraps a secret the way Windows would, and a Firebase project that exists
// only in memory. Shared with IdMaker.App.Tests, which links this file to
// drive the real window against the same pretend project.

using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using IdMaker.Core;

namespace IdMaker.Tests;

/// <summary>Answers the register's requests from a function, and counts them.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, string, Task<HttpResponseMessage>> _answer;
    public List<string> Requests { get; } = new();

    public FakeHttp(Func<HttpRequestMessage, string, Task<HttpResponseMessage>> answer) { _answer = answer; }

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Requests) Requests.Add($"{request.Method} {request.RequestUri}");
        return await _answer(request, body);
    }
}

/// <summary>Wraps a secret the way Windows would, only reversibly and in plain sight, and counts how often it is asked.</summary>
internal sealed class FakeKeeper : ISecretKeeper
{
    public bool Broken { get; set; }
    public string? Protect(string secret) => Broken ? null : "kept:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(secret));
    public string? Unprotect(string kept)
    {
        if (Broken || !kept.StartsWith("kept:", StringComparison.Ordinal)) return null;
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(kept[5..])); }
        catch (FormatException) { return null; }
    }
}

/// <summary>
/// A Firebase project that exists only in memory: sign-in, renewing a
/// sign-in, and the register's list in Firestore, answering the same
/// requests with the same shapes and refusals as the real services, and
/// holding to the register's rules (members only; a card is created as whoever
/// asks, corrected with its number and issuer as they were, or removed).
/// </summary>
internal sealed class FakeFirebase
{
    public const string Email = "hr@apg.test";
    public const string Password = "correct horse";
    public const string Uid = "uid-hr";

    /// <summary>A project that does not exist ("demo-" projects are never served by Firebase), so a test that slipped past FakeHttp could not reach anybody's data.</summary>
    public static readonly RegisterProject Project = new("demo-idmaker", "test-api-key");

    /// <param name="Kiosk">An attendance kiosk's account: no member, but it reads the register.</param>
    public sealed record Account(string Password, string Uid, bool Member = true, bool Disabled = false, bool Kiosk = false);

    public Dictionary<string, Account> Accounts { get; } = new() { [Email] = new Account(Password, Uid) };
    /// <summary>The list, by path under idreg: "APG-2026-124", or "APG-2026-124/replacements/20261117T013000000Z".</summary>
    public SortedDictionary<string, JsonObject> Docs { get; } = new(StringComparer.Ordinal);
    /// <summary>The computer is offline: every request fails before it is answered.</summary>
    public bool Offline { get; set; }
    /// <summary>The register (not sign-in) answers every request with this.</summary>
    public HttpStatusCode? Failing { get; set; }
    /// <summary>Reads of the list wait for this before they answer.</summary>
    public Task? ListGate { get; set; }
    /// <summary>
    /// How a create of a document that is already there is refused: 409 when Firestore looks before asking the
    /// rules, 403 when the rules (which allow no change) answer first. The app must take either.
    /// </summary>
    public HttpStatusCode AlreadyThere { get; set; } = HttpStatusCode.Conflict;
    /// <summary>The rules take changes to issued IDs. False is the rules as they were before: create and nothing else.</summary>
    public bool TakesChanges { get; set; } = true;
    /// <summary>Writes wait for this before they are made.</summary>
    public Task? WriteGate { get; set; }
    /// <summary>A write is made, but its answer is lost on the way back.</summary>
    public bool LoseNextAnswer { get; set; }
    public int SignIns { get; private set; }
    public int Renewals { get; private set; }
    public int Lists { get; private set; }
    public int Creates { get; private set; }
    /// <summary>The body of the last commit.</summary>
    public string LastChange { get; private set; } = "";
    public FakeHttp Http { get; }
    public List<string> Requests => Http.Requests;

    private readonly Dictionary<string, string> _passes = new();        // id token -> uid
    private readonly Dictionary<string, string> _renewals = new();      // refresh token -> uid
    private readonly Dictionary<string, (JsonObject Fields, string At)> _written = new();
    private int _n;

    public FakeFirebase() { Http = new FakeHttp(Answer); }

    /// <summary>Every pass handed out so far stops working, as it does after an hour.</summary>
    public void ExpirePasses() => _passes.Clear();
    /// <summary>Every sign-in is cancelled, as when a password is changed or an account turned off.</summary>
    public void CancelSignIns() { _passes.Clear(); _renewals.Clear(); }

    public void Put(RegisterEntry e, string by = "uid-someone-else") => Docs[e.Id] = Fields(e, by);

    public RegisterEntry? Get(string path) => Docs.TryGetValue(path, out var f) ? Entry(path, f) : null;

    private static JsonObject Fields(RegisterEntry e, string by) => new()
    {
        ["id"] = S(e.Id), ["year"] = new JsonObject { ["integerValue"] = e.Year.ToString() }, ["seq"] = new JsonObject { ["integerValue"] = e.Seq.ToString() },
        ["name"] = S(e.Name), ["title"] = S(e.Title), ["issuedAt"] = S(e.IssuedAt), ["replacement"] = new JsonObject { ["booleanValue"] = e.Replacement },
        ["by"] = S(by),
    };

    /// <summary>When a document was last written. A test that puts another in its place has written it too.</summary>
    public string UpdateTime(string path)
    {
        if (!_written.TryGetValue(path, out var w) || !ReferenceEquals(w.Fields, Docs[path])) _written[path] = w = (Docs[path], $"2026-12-01T00:00:00.{++_n:000000}Z");
        return w.At;
    }

    private JsonObject Doc(string path) => new() { ["name"] = Name(path), ["fields"] = Docs[path].DeepClone(), ["updateTime"] = UpdateTime(path) };

    private static string Name(string doc) => $"projects/{Project.ProjectId}/databases/(default)/documents/keystone/{Project.Company}/idreg/{doc}";

    private static HttpResponseMessage Denied() => Error(HttpStatusCode.Forbidden, "Missing or insufficient permissions.", "PERMISSION_DENIED");

    // the rules for a new card: signed as whoever asks, under its own number, and not said to be corrected
    private static bool MayCreate(string path, JsonObject f, string who) =>
        V(f, "by") == who && V(f, "id") == path.Split('/')[0] && !f.ContainsKey("editedBy") && !f.ContainsKey("editedAt");

    // the rules for a corrected one: whose it is, when it was issued and who issued it stay, and it says who corrected it
    private static bool MayCorrect(JsonObject was, JsonObject f, string who) =>
        new[] { "id", "year", "seq", "by", "byEmail", "issuedAt", "replacement" }.All(k => JsonNode.DeepEquals(was[k], f[k]))
        && !(was.ContainsKey("kind") && !f.ContainsKey("kind")) && V(f, "editedBy") == who && V(f, "editedAt").EndsWith('Z') && KeepsEdits(was, f, who);

    // every earlier correction stays as it was, and at most one is added, by whoever corrects it, at the time the document says
    private static bool KeepsEdits(JsonObject was, JsonObject f, string who)
    {
        static JsonArray Edits(JsonObject d) => d["edits"]?["arrayValue"]?["values"] as JsonArray ?? new JsonArray();
        var (old, now) = (Edits(was), Edits(f));
        if (now.Count < old.Count || now.Count > old.Count + 1 || !old.Select((e, i) => JsonNode.DeepEquals(e, now[i])).All(same => same)) return false;
        return now.Count == old.Count || now[^1]!["mapValue"]!["fields"] is JsonObject added && V(added, "by") == who && V(added, "at") == V(f, "editedAt");
    }

    private HttpResponseMessage Commit(string body, string who)
    {
        // SAFETY: the client always sends its writes as a list; a test that does not is wrong and should fail here.
        var writes = (JsonArray)JsonNode.Parse(body)!["writes"]!;
        var prefix = Name("");
        var after = new Dictionary<string, JsonObject?>();
        foreach (var write in writes)
        {
            var path = (write!["delete"] ?? write["update"]!["name"])!.ToString()[prefix.Length..];
            var there = Docs.ContainsKey(path);
            if (!TakesChanges) return Denied();
            if (write["delete"] is not null)
            {
                if (!there) return Error(HttpStatusCode.NotFound, "No document to update: " + Name(path), "NOT_FOUND");
                if (write["currentDocument"]?["updateTime"]?.ToString() != UpdateTime(path)) return Stale();
                after[path] = null;
                continue;
            }
            if (write["currentDocument"]?["updateTime"]?.ToString() is { } asRead)
            {
                // SAFETY: as below.
                var corrected = (JsonObject)write["update"]!["fields"]!.DeepClone();
                // a document that has gone would be created by this, and the rules take no new card that says it was corrected
                if (!there || !MayCorrect(Docs[path], corrected, who)) return Denied();
                if (asRead != UpdateTime(path)) return Stale();
                after[path] = corrected;
                continue;
            }
            if (write["currentDocument"]?["exists"]?.ToString() != "false") return Denied();
            if (there) return AlreadyThere == HttpStatusCode.Conflict ? Error(HttpStatusCode.Conflict, "Document already exists: " + Name(path), "ALREADY_EXISTS") : Denied();
            // SAFETY: DeepClone of a JsonObject is a JsonObject, and a document always has its fields.
            var fields = (JsonObject)write["update"]!["fields"]!.DeepClone();
            if (!MayCreate(path, fields, who)) return Denied();
            after[path] = fields;
        }
        foreach (var (path, fields) in after)
        {
            if (fields is null) Docs.Remove(path); else Docs[path] = fields;
        }
        return FakeHttp.Json("{\"writeResults\":[],\"commitTime\":\"2026-12-01T00:00:00Z\"}");
    }

    private static HttpResponseMessage Stale() =>
        Error(HttpStatusCode.BadRequest, "the stored version does not match the required base version", "FAILED_PRECONDITION");

    private static JsonObject S(string v) => new() { ["stringValue"] = v };
    private static string V(JsonObject f, string name) =>
        f[name] is JsonObject o ? (o["stringValue"] ?? o["integerValue"] ?? o["booleanValue"])?.ToString() ?? "" : "";

    private static RegisterEntry Entry(string path, JsonObject f) => new()
    {
        Id = path.Split('/')[0], Name = V(f, "name"), Title = V(f, "title"), IssuedAt = V(f, "issuedAt"),
        Year = int.TryParse(V(f, "year"), out var y) ? y : 0, Seq = int.TryParse(V(f, "seq"), out var q) ? q : 0,
        Replacement = V(f, "replacement") == "true",
    };

    private static HttpResponseMessage Error(HttpStatusCode status, string message, string state = "") =>
        FakeHttp.Json(new JsonObject { ["error"] = new JsonObject { ["code"] = (int)status, ["message"] = message, ["status"] = state } }.ToJsonString(), status);

    private static Dictionary<string, string> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : "");

    private async Task<HttpResponseMessage> Answer(HttpRequestMessage request, string body)
    {
        if (Offline) throw new HttpRequestException(HttpRequestError.ConnectionError, "no route to host");
        // SAFETY: HttpClient never sends a request without an address.
        var uri = request.RequestUri!;
        var query = Query(uri);

        if (uri.Host == "identitytoolkit.googleapis.com")
        {
            SignIns++;
            if (query.GetValueOrDefault("key") != Project.ApiKey) return Error(HttpStatusCode.BadRequest, "API key not valid. Please pass a valid API key.", "INVALID_ARGUMENT");
            var asked = JsonNode.Parse(body)!;
            var email = asked["email"]?.ToString() ?? "";
            if (!Accounts.TryGetValue(email, out var account) || account.Password != asked["password"]?.ToString()) return Error(HttpStatusCode.BadRequest, "INVALID_LOGIN_CREDENTIALS");
            if (account.Disabled) return Error(HttpStatusCode.BadRequest, "USER_DISABLED");
            var (pass, renewal) = ($"pass-{++_n}", $"renewal-{_n}");
            _passes[pass] = account.Uid;
            _renewals[renewal] = account.Uid;
            return FakeHttp.Json(new JsonObject { ["idToken"] = pass, ["refreshToken"] = renewal, ["localId"] = account.Uid, ["email"] = email, ["expiresIn"] = "3600" }.ToJsonString());
        }

        if (uri.Host == "securetoken.googleapis.com")
        {
            Renewals++;
            var form = body.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            if (form.GetValueOrDefault("grant_type") != "refresh_token" || !_renewals.TryGetValue(form.GetValueOrDefault("refresh_token") ?? "", out var uid))
                return Error(HttpStatusCode.BadRequest, "TOKEN_EXPIRED");
            if (Accounts.Values.Any(a => a.Uid == uid && a.Disabled)) return Error(HttpStatusCode.BadRequest, "USER_DISABLED");
            var pass = $"pass-{++_n}";
            _passes[pass] = uid;
            return FakeHttp.Json(new JsonObject { ["id_token"] = pass, ["refresh_token"] = form["refresh_token"], ["expires_in"] = "3600", ["user_id"] = uid }.ToJsonString());
        }

        if (uri.Host != "firestore.googleapis.com") return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (Failing is { } failing) return new HttpResponseMessage(failing);
        var company = $"/v1/projects/{Project.ProjectId}/databases/(default)/documents/keystone/{Project.Company}";
        var (root, members) = ($"{company}/idreg", $"{company}/members/");
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        var commit = path == $"/v1/projects/{Project.ProjectId}/databases/(default)/documents:commit";
        if (!commit && !path.StartsWith(root, StringComparison.Ordinal) && !path.StartsWith(members, StringComparison.Ordinal)) return Error(HttpStatusCode.Forbidden, "Missing or insufficient permissions.", "PERMISSION_DENIED");
        var bearer = request.Headers.Authorization is { Scheme: "Bearer", Parameter: { } p } ? p : "";
        if (!_passes.TryGetValue(bearer, out var who)) return Error(HttpStatusCode.Unauthorized, "Request had invalid authentication credentials.", "UNAUTHENTICATED");
        var reads = request.Method == HttpMethod.Get && path.StartsWith(root, StringComparison.Ordinal);
        if (!Accounts.Values.Any(a => a.Uid == who && (a.Member || (a.Kiosk && reads)))) return Denied();
        if (path.StartsWith(members, StringComparison.Ordinal))
        {
            if (request.Method != HttpMethod.Get) return Denied();
            return Accounts.Values.Any(a => a.Member && a.Uid == path[members.Length..])
                ? FakeHttp.Json(new JsonObject { ["name"] = path["/v1/".Length..], ["fields"] = new JsonObject { ["role"] = S("staff") } }.ToJsonString())
                : Error(HttpStatusCode.NotFound, "Document not found.", "NOT_FOUND");
        }
        if (request.Method != HttpMethod.Get && WriteGate is { } writes) await writes;
        if (commit)
        {
            LastChange = body;
            var done = Commit(body, who);
            if (done.IsSuccessStatusCode && LoseNextAnswer) { LoseNextAnswer = false; throw new HttpRequestException("connection reset"); }
            return done;
        }
        var rest = path[root.Length..].Trim('/');

        // a list: the register itself, or one card's replacements
        if (request.Method == HttpMethod.Get && (rest.Length == 0 || rest.EndsWith("/replacements", StringComparison.Ordinal)))
        {
            if (rest.Length == 0) Lists++;
            if (rest.Length == 0 && ListGate is { } gate) await gate;
            var size = int.TryParse(query.GetValueOrDefault("pageSize"), out var n) ? n : 300;
            var from = int.TryParse(query.GetValueOrDefault("pageToken"), out var t) ? t : 0;
            var top = Docs.Where(d => rest.Length == 0 ? !d.Key.Contains('/') : d.Key.StartsWith(rest + "/", StringComparison.Ordinal)).ToList();
            var answer = new JsonObject();
            var page = top.Skip(from).Take(size).ToList();
            if (page.Count > 0) answer["documents"] = new JsonArray(page.Select(d => (JsonNode)Doc(d.Key)).ToArray());
            if (from + size < top.Count) answer["nextPageToken"] = (from + size).ToString();
            return FakeHttp.Json(answer.ToJsonString());
        }

        if (request.Method == HttpMethod.Get)
        {
            return Docs.ContainsKey(rest)
                ? FakeHttp.Json(Doc(rest).ToJsonString())
                : Error(HttpStatusCode.NotFound, "Document not found.", "NOT_FOUND");
        }

        // the rules: a card is created as the account asking; every other way of writing is refused
        if (request.Method != HttpMethod.Post) return Error(HttpStatusCode.Forbidden, "Missing or insufficient permissions.", "PERMISSION_DENIED");
        Creates++;
        var id = query.GetValueOrDefault("documentId") ?? "";
        var key = rest.Length == 0 ? id : $"{rest}/{id}";
        // SAFETY: the client always sends a document with its fields; a test that does not is wrong and should fail here.
        var fields = (JsonObject)JsonNode.Parse(body)!["fields"]!;
        if (id.Length == 0 || V(fields, "by") != who || fields.ContainsKey("editedBy") || fields.ContainsKey("editedAt")) return Error(HttpStatusCode.Forbidden, "Missing or insufficient permissions.", "PERMISSION_DENIED");
        if (Docs.ContainsKey(key))
        {
            return AlreadyThere == HttpStatusCode.Conflict
                ? Error(HttpStatusCode.Conflict, "Document already exists: " + Name(key), "ALREADY_EXISTS")
                : Error(HttpStatusCode.Forbidden, "Missing or insufficient permissions.", "PERMISSION_DENIED");
        }
        // SAFETY: DeepClone of a JsonObject is a JsonObject.
        Docs[key] = (JsonObject)fields.DeepClone();
        if (LoseNextAnswer) { LoseNextAnswer = false; throw new HttpRequestException("connection reset"); }
        return FakeHttp.Json(new JsonObject { ["name"] = Name(key), ["fields"] = fields.DeepClone() }.ToJsonString());
    }
}
