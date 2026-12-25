// Correcting and removing an issued ID.
//
// Issuing a card creates its document and nothing else (Register.cs). This
// file holds the only requests that change or remove one, and each is made
// because an operator asked for that one ID:
//
//   the words        one commit: the document written whole, on the
//                    condition that it is still as it was when it was read
//   the number       one commit: the new number's document created, the old
//                    one deleted, its replacements moved with it
//   taking it away   one commit: the document and its replacements deleted
//
// Nothing is queued. A card the register holds is changed there or not at
// all, so what is on this computer never says something the register was
// never told. A card still waiting to be sent, and known never to have been,
// is changed in the outbox; one that may have got there is looked for first.
//
// register/README.md has the requests as the rules in apg-keystone expect them.

using System.Net;
using System.Text.Json.Nodes;

namespace IdMaker.Core;

/// <summary>Where an issued ID's record is.</summary>
internal enum HeldIn
{
    /// <summary>On this computer only.</summary>
    Here,
    /// <summary>In the outbox, never sent.</summary>
    Waiting,
    /// <summary>In the shared register.</summary>
    Shared,
    /// <summary>The register holds this number for another card: this one is a duplicate.</summary>
    SomebodyElses,
}

/// <summary>An issued ID as it was read, to be changed or removed.</summary>
/// <param name="Local">This computer's own entry; for an ID only the register has, the register's.</param>
/// <param name="Entry">What the operator is shown to correct.</param>
internal sealed record IssuedRecord(HeldIn Held, RegisterEntry Local, RegisterEntry Entry)
{
    /// <summary>The register's document: its fields as they came, and the moment it was last written, which the change is conditional on.</summary>
    public JsonObject Fields { get; init; } = new();
    public string UpdateTime { get; init; } = "";
    /// <summary>The cards in the outbox under this number, when it is Waiting: the first card, a replacement, or both.</summary>
    public IReadOnlyList<RegisterEntry> Outbox { get; init; } = Array.Empty<RegisterEntry>();
    /// <summary>Whose the number is, when it is somebody else's.</summary>
    public RegisterEntry? Holder { get; init; }
    /// <summary>There is a shared register, and it does not have this ID.</summary>
    public bool NotInRegister { get; init; }
    /// <summary>The register's words were not the ones this computer had. They are now.</summary>
    public bool ChangedElsewhere { get; init; }
    /// <summary>Only a replacement card is waiting: the first card is in the register already.</summary>
    public bool OnlyReplacementWaits => Held == HeldIn.Waiting && Outbox.All(e => e.Replacement);
}

internal enum CorrectionOutcome
{
    Done,
    /// <summary>It is not as it was when it was read. Nothing was changed.</summary>
    Changed,
    /// <summary>The new number belongs to somebody. Nothing was changed.</summary>
    Taken,
    /// <summary>It could not be done; Message says why.</summary>
    Refused,
}

internal sealed record CorrectionAnswer(CorrectionOutcome Outcome, string Message = "");

public sealed partial class Register
{
    private const string StillWriting = "Cards are still being written to the shared register. Try again in a moment.";
    private const string NothingChanged = " Nothing was changed.";
    private const string NotAllowed = "The shared register did not allow it: it does not take changes to issued IDs yet, or this account may not make them."
        + NothingChanged + " Ask the CEO, or whoever looks after Keystone.";

    /// <summary>One document of the register, as it is read to be changed.</summary>
    private sealed record Held(JsonObject Fields, string UpdateTime, RegisterEntry Entry, string Path);

    /// <summary>
    /// Read an issued ID before it is changed. A card the shared register
    /// holds is read from there, now, not from memory. Record is null when
    /// it could not be read; Problem says why.
    /// </summary>
    internal async Task<(IssuedRecord? Record, string Problem)> ReadIssued(RegisterEntry local)
    {
        if (!Shared) return (new IssuedRecord(HeldIn.Here, local, local), "");
        // not waited for: with the register out of reach a print of many cards can hold the turn for minutes
        if (!await _writing.WaitAsync(0).ConfigureAwait(false)) return (null, StillWriting);
        try { return await ReadIssuedCore(local).ConfigureAwait(false); }
        catch (RegisterException e) { return (null, e.Message + NothingChanged); }
        finally { _writing.Release(); }
    }

    private async Task<(IssuedRecord? Record, string Problem)> ReadIssuedCore(RegisterEntry local)
    {
        if (Refused.FirstOrDefault(r => r.Card.Id == local.Id && r.Card.IssuedAt == local.IssuedAt) is { } refused)
            return (new IssuedRecord(HeldIn.SomebodyElses, local, local) { Holder = refused.Holder }, "");
        if (NeverSent(local) is { } waiting) return (waiting, "");

        if (Who() is not { } who)
            return (null, (SignInProblem.Length > 0 ? SignInProblem : SignInFirst) + " An issued ID in it is changed there, so it cannot be changed until then.");

        // Sent once with the answer lost, or left by an older version: is it there after all?
        foreach (var card in OutboxOf(local.Id).Where(c => !IsUnsent(c)))
        {
            if (await GotThere(card, who).ConfigureAwait(false)) SetWaiting(card, false);
            else SetUnsent(card, true);
        }
        if (NeverSent(local) is { } still) return (still, "");

        var there = await ReadHeld(local.Id).ConfigureAwait(false);
        NoteEdits(local.Id, there?.Fields);
        if (there is null)
        {
            lock (_gate) _index?.Remove(local.Id);
            if (!IsHere(local.Id)) return (null, $"{local.Id} is no longer in the shared register: it was removed, or given another number, on another computer.");
            return (new IssuedRecord(HeldIn.Here, local, local) { NotInRegister = true }, "");
        }
        if (!IsHere(local.Id))
        {
            // listed from the register alone, so whatever the register says now is this ID
            NoteShared(there.Entry);
            return (new IssuedRecord(HeldIn.Shared, there.Entry, there.Entry) { Fields = there.Fields, UpdateTime = there.UpdateTime, ChangedElsewhere = there.Entry != local }, "");
        }
        if (!await IsCardOf(local, there).ConfigureAwait(false))
        {
            NoteShared(there.Entry);
            return (new IssuedRecord(HeldIn.SomebodyElses, local, local) { Holder = there.Entry }, "");
        }

        // The document is the first card. When this computer has a replacement printed since, with the name
        // it was printed with (a married name), that is the later word, unless the document was corrected after it.
        var printedSince = local.Replacement && local.IssuedAt != there.Entry.IssuedAt
            && string.CompareOrdinal(Value(there.Fields[RegisterFields.EditedAt]), local.IssuedAt) < 0;
        var entry = printedSince ? local : there.Entry;
        var changed = !printedSince && !SameWords(entry, local);
        if (changed)
        {
            local = entry with { IssuedAt = local.IssuedAt, Replacement = local.Replacement };
            Record(local);
        }
        return (new IssuedRecord(HeldIn.Shared, local, entry) { Fields = there.Fields, UpdateTime = there.UpdateTime, ChangedElsewhere = changed }, "");
    }

    /// <summary>Is this number on this computer's own list?</summary>
    private bool IsHere(string id) { lock (_gate) return ReadLocal().Any(e => e.Id == id); }

    private SavedSignIn? Who() { lock (_gate) return SignInState(); }

    private List<RegisterEntry> OutboxOf(string id) { lock (_gate) return ReadOutbox().Where(e => e.Id == id).ToList(); }

    private bool IsUnsent(RegisterEntry e) { lock (_gate) return ReadUnsent().Contains(UnsentMark(e)); }

    /// <summary>The record of a card waiting here that the register has certainly not seen; null for any other.</summary>
    private IssuedRecord? NeverSent(RegisterEntry local)
    {
        var cards = OutboxOf(local.Id);
        return cards.Count > 0 && cards.All(IsUnsent) ? new IssuedRecord(HeldIn.Waiting, local, local) { Outbox = cards } : null;
    }

    private static bool SameWords(RegisterEntry a, RegisterEntry b) => a with { IssuedAt = b.IssuedAt, Replacement = b.Replacement } == b;

    private static bool SameName(RegisterEntry a, RegisterEntry b) =>
        a.Name.Length > 0 && Naming.SameText(Naming.CollapseSpaces(a.Name), Naming.CollapseSpaces(b.Name));

    /// <summary>Did this waiting card reach the register after all?</summary>
    private async Task<bool> GotThere(RegisterEntry card, SavedSignIn who)
    {
        if (await ReadHeld(card.Id).ConfigureAwait(false) is not { } there) return false;
        if (there.Entry.IssuedAt == card.IssuedAt && (Value(there.Fields[RegisterFields.By]) == who.Uid || SameName(there.Entry, card))) return true;
        return card.Replacement && await ReadHeld($"{card.Id}/replacements/{ReplacementName(card)}").ConfigureAwait(false) is not null;
    }

    /// <summary>
    /// Is the register's document this computer's card, or somebody else's
    /// under the same number? The same moment of issue, the same name, or
    /// one of its replacements makes it the same.
    /// </summary>
    private async Task<bool> IsCardOf(RegisterEntry local, Held there) =>
        there.Entry.IssuedAt == local.IssuedAt || SameName(there.Entry, local)
        || (local.Replacement && (await ReadReplacements(local.Id).ConfigureAwait(false)).Any(r => r.Entry.IssuedAt == local.IssuedAt));

    /* ---- reading a document, to change it ------------------------- */

    private static string PathUrl(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private RegisterProject TheProject => Project ?? throw new RegisterException("This copy of the app has no shared register.");

    /// <summary>One document, or null when there is none. Throws when the register cannot say.</summary>
    private async Task<Held?> ReadHeld(string path)
    {
        var answer = await Ask(HttpMethod.Get, $"{TheProject.Documents}/{ListName}/{PathUrl(path)}").ConfigureAwait(false);
        if (answer.Status == HttpStatusCode.NotFound) return null;
        if (answer.Status != HttpStatusCode.OK) throw new RegisterException(Refusal(answer));
        return ParseHeld(answer.Body, path) ?? throw new RegisterException("The shared register answered, but not with this ID. Try once more.");
    }

    private static Held? ParseHeld(JsonNode? doc, string path) =>
        ParseEntry(doc) is { } entry && Text(doc?["updateTime"]) is { Length: > 0 } updated
            ? new Held(doc?["fields"] as JsonObject ?? new JsonObject(), updated, entry with { Id = path.Split('/')[0] }, path)
            : null;

    private async Task<List<Held>> ReadReplacements(string id)
    {
        var found = new List<Held>();
        var page = "";
        for (var n = 0; n < MostPages; n++)
        {
            var url = $"{TheProject.Documents}/{ListName}/{Uri.EscapeDataString(id)}/replacements?pageSize={PageSize}" + (page.Length > 0 ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            var answer = await Ask(HttpMethod.Get, url).ConfigureAwait(false);
            if (answer.Status != HttpStatusCode.OK) throw new RegisterException(Refusal(answer));
            foreach (var doc in answer.Body?["documents"] as JsonArray ?? new JsonArray())
            {
                var name = Text(doc?["name"]);
                // one that cannot be read cannot be moved or deleted either, and must not be left behind unsaid
                found.Add(ParseHeld(doc, $"{id}/replacements/{name[(name.LastIndexOf('/') + 1)..]}")
                    ?? throw new RegisterException($"A replacement card under {id} could not be read. Tell IT."));
            }
            page = Text(answer.Body?["nextPageToken"]);
            if (page.Length == 0) break;
        }
        return found;
    }

    /* ---- changing it ---------------------------------------------- */

    /// <summary>
    /// Make this issued ID say what `to` says: the words, the kind, and the
    /// number when it is another. When it was issued, and whether as a
    /// replacement, stay as they were.
    /// </summary>
    internal Task<CorrectionAnswer> ChangeIssued(IssuedRecord record, RegisterEntry to) => Correct(record, to);

    /// <summary>Take this issued ID, and its replacements, off the register it is in and off this computer's list. Its number is free after.</summary>
    internal Task<CorrectionAnswer> RemoveIssued(IssuedRecord record) => Correct(record, null);

    private async Task<CorrectionAnswer> Correct(IssuedRecord record, RegisterEntry? to)
    {
        if (!await _writing.WaitAsync(0).ConfigureAwait(false)) return new CorrectionAnswer(CorrectionOutcome.Refused, StillWriting);
        try
        {
            return record.Held switch
            {
                HeldIn.Shared => await CorrectShared(record, to).ConfigureAwait(false),
                HeldIn.SomebodyElses when to is not null => new CorrectionAnswer(CorrectionOutcome.Refused, $"{record.Local.Id} is somebody else’s number." + NothingChanged),
                _ => CorrectHere(record, to),
            };
        }
        catch (RegisterException e) { return new CorrectionAnswer(CorrectionOutcome.Refused, e.Message + NothingChanged); }
        finally { _writing.Release(); }
    }

    /// <summary>A card on this computer only, or in the outbox and never sent. Nobody is asked.</summary>
    private CorrectionAnswer CorrectHere(IssuedRecord record, RegisterEntry? to)
    {
        var from = record.Local;
        lock (_gate)
        {
            var outbox = ReadOutbox();
            var cards = outbox.Where(e => e.Id == from.Id).ToList();
            var unsent = ReadUnsent();
            // sent, or made again, since it was read
            if (!ReadLocal().Contains(from) || !cards.SequenceEqual(record.Outbox) || cards.Any(c => !unsent.Contains(UnsentMark(c))))
                return new CorrectionAnswer(CorrectionOutcome.Changed);

            if (to is not null && to.Id != from.Id)
            {
                if (record.OnlyReplacementWaits)
                    return new CorrectionAnswer(CorrectionOutcome.Refused,
                        $"This replacement card is still waiting to be written to the shared register, under {from.Id}. Its number can be changed once it is there." + NothingChanged);
                if ((ReadLocal().Concat(outbox).FirstOrDefault(e => e.Id == to.Id) ?? _index?.GetValueOrDefault(to.Id)) is { } holder) return TakenBy(holder);
            }

            if (cards.Count > 0)
            {
                // where each stands in the line is kept: a first card goes before its replacement
                var after = to is null ? outbox.Where(e => e.Id != from.Id) : outbox.Select(e => e.Id == from.Id ? Kept(to, e) : e);
                unsent.ExceptWith(cards.Select(UnsentMark));
                // the marks first: if the app stops in between, the card is one to look for, never one wrongly taken as unsent
                WriteUnsent(unsent);
                WriteOutbox(after.ToList());
                if (to is not null) unsent.UnionWith(cards.Select(c => UnsentMark(Kept(to, c))));
                WriteUnsent(unsent);
            }
            if (record.Held == HeldIn.SomebodyElses)
            {
                var left = _store.Read(RefusedKey, new List<RefusedCard>()).Where(r => r.Card.Id != from.Id || r.Card.IssuedAt != from.IssuedAt).ToList();
                if (left.Count == 0) ClearRefused(); else _store.Write(RefusedKey, left);
            }
            // the first card in the register was hidden behind this replacement in memory: read it again
            if (record.OnlyReplacementWaits && to is null) _index = null;
            Applied(from, to, inRegister: null);
        }
        return new CorrectionAnswer(CorrectionOutcome.Done);
    }

    /// <summary>These words, on a card issued when, and as, that one was.</summary>
    private static RegisterEntry Kept(RegisterEntry words, RegisterEntry card) => words with { IssuedAt = card.IssuedAt, Replacement = card.Replacement };

    private static CorrectionAnswer TakenBy(RegisterEntry holder) => new(CorrectionOutcome.Taken,
        $"{holder.Id} was already issued to {holder.Name}{(holder.IssuedOn.Length > 0 ? " on " + holder.IssuedOn : "")}." + NothingChanged + " Use a different number.");

    /// <summary>The change is made: this computer's list and its memory of the register follow.</summary>
    /// <param name="inRegister">The register's document as it now is (when removed, as it was), or null when the change was made here only.</param>
    private void Applied(RegisterEntry from, RegisterEntry? to, RegisterEntry? inRegister)
    {
        lock (_gate)
        {
            // an ID only the register has is not put on this computer's own list by correcting it
            var here = IsHere(from.Id);
            var list = ReadLocal().Where(e => e.Id != from.Id && e.Id != to?.Id).ToList();
            if (to is not null && here) list.Add(Kept(to, from));
            _store.Write(Key, list);
            _corrections++;
            // made here only: what memory says of the number is touched only when it says this card
            if (_index is null || (inRegister is null && !ReadIndexed(from) && to is not null)) return;
            if (inRegister is not null || ReadIndexed(from)) _index.Remove(from.Id);
            if (to is not null) _index[to.Id] = inRegister ?? Kept(to, from);
        }
    }

    private bool ReadIndexed(RegisterEntry card) => _index?.GetValueOrDefault(card.Id) is { } e && e.IssuedAt == card.IssuedAt;

    /* ---- changing it in the shared register ------------------------ */

    private async Task<CorrectionAnswer> CorrectShared(IssuedRecord record, RegisterEntry? to)
    {
        var project = TheProject;
        var who = Who() ?? throw new RegisterException(SignInProblem.Length > 0 ? SignInProblem : SignInFirst);
        var id = record.Local.Id;
        var moved = to is not null && to.Id != id;
        var stamp = RegisterEntry.Stamp(Clock().UtcDateTime);
        var writes = new JsonArray();
        JsonObject? made = null;
        if (to is not null && !moved)
        {
            // the whole document as it was, the words put right, and who did it
            var fields = Reworded(record.Fields, to);
            fields[RegisterFields.EditedBy] = Str(who.Uid);
            fields[RegisterFields.EditedAt] = Str(stamp);
            AddEdit(record.Fields, fields, who, stamp);
            made = fields;
            // a commit and not a PATCH: the Firestore emulator, which the rules are tested in, misreads a PATCH's updateTime
            writes.Add(new JsonObject
            {
                ["update"] = new JsonObject { ["name"] = project.DocumentName(id), ["fields"] = fields },
                ["currentDocument"] = new JsonObject { ["updateTime"] = record.UpdateTime },
            });
        }
        else
        {
            var replacements = await ReadReplacements(id).ConfigureAwait(false);
            var deletes = new List<JsonNode> { DeleteOf(project, id, record.UpdateTime) };
            if (to is not null)
            {
                made = AsNew(Reworded(record.Fields, to), to, who);
                AddEdit(record.Fields, made, who, stamp);
                writes.Add(CreateOf(project, to.Id, made));
            }
            foreach (var r in replacements)
            {
                if (to is not null) writes.Add(CreateOf(project, to.Id + r.Path[id.Length..], AsNew(Clone(r.Fields), to, who)));
                deletes.Add(DeleteOf(project, r.Path, r.UpdateTime));
            }
            // shortcut: a replacement recorded by another computer between this read and the commit stays under the
            // old number, where Firestore keeps it with no card above it; revisit if one is ever found there
            foreach (var d in deletes) writes.Add(d);
        }

        Answer answer;
        try { answer = await Ask(HttpMethod.Post, project.CommitUrl, new JsonObject { ["writes"] = writes }).ConfigureAwait(false); }
        catch (RegisterException e) when (e.MayHaveArrived)
        {
            return await AfterSilence(record, to, stamp, who, e.Message).ConfigureAwait(false);
        }
        if ((int)answer.Status >= 500) return await AfterSilence(record, to, stamp, who, Refusal(answer)).ConfigureAwait(false);
        if (answer.Status == HttpStatusCode.OK)
        {
            NoteEdits(id, null);
            if (to is not null) NoteEdits(to.Id, made);
            Applied(record.Local, to, InRegister(to ?? record.Entry, record));
            return new CorrectionAnswer(CorrectionOutcome.Done);
        }
        return await WhyNot(record, to, answer).ConfigureAwait(false);
    }

    /// <summary>What the register's document says after the change: its own moment of issue, with these words.</summary>
    private static RegisterEntry InRegister(RegisterEntry to, IssuedRecord record) =>
        Kept(to, new RegisterEntry { IssuedAt = Value(record.Fields["issuedAt"]), Replacement = Value(record.Fields["replacement"]) == "true" });

    // SAFETY: DeepClone of a JsonObject is a JsonObject.
    private static JsonObject Clone(JsonObject fields) => (JsonObject)fields.DeepClone();

    /// <summary>The document's fields with the words of `to`. The number, the issue and who issued it are not words; a kind is added or changed, never taken away.</summary>
    private static JsonObject Reworded(JsonObject fields, RegisterEntry to)
    {
        var after = Clone(fields);
        foreach (var name in new[] { "name", "title", "last", "first", "middle", "suffix", "role1", "role2" }) after[name] = Str(RegisterFields.Named(name).TextOf(to));
        if (RegisterFields.Named("kind").Sent(to) is { Length: > 0 } kind) after["kind"] = Str(kind);
        return after;
    }

    /// <summary>The same fields as a new document under `to`'s number, made by whoever is signed in.</summary>
    private static JsonObject AsNew(JsonObject fields, RegisterEntry to, SavedSignIn who)
    {
        fields["id"] = Str(to.Id);
        fields["year"] = Whole(to.Year);
        fields["seq"] = Whole(to.Seq);
        SignAs(fields, who);
        fields.Remove(RegisterFields.EditedBy);
        fields.Remove(RegisterFields.EditedAt);
        return fields;
    }

    private static JsonObject CreateOf(RegisterProject project, string path, JsonObject fields) => new()
    {
        ["update"] = new JsonObject { ["name"] = project.DocumentName(path), ["fields"] = fields.DeepClone() },
        ["currentDocument"] = new JsonObject { ["exists"] = false },
    };

    private static JsonObject DeleteOf(RegisterProject project, string path, string updateTime) => new()
    {
        ["delete"] = project.DocumentName(path),
        ["currentDocument"] = new JsonObject { ["updateTime"] = updateTime },
    };

    /// <summary>
    /// The register said no. As with issuing, why is settled by looking and
    /// not by the status alone: the rules answer 403 to a change they do not
    /// allow, and also to one of a document that has gone or a number that
    /// has been taken.
    /// </summary>
    private async Task<CorrectionAnswer> WhyNot(IssuedRecord record, RegisterEntry? to, Answer no)
    {
        if (no.Status is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests) return new CorrectionAnswer(CorrectionOutcome.Refused, Refusal(no) + NothingChanged);
        if (to is not null && to.Id != record.Local.Id && await ReadHeld(to.Id).ConfigureAwait(false) is { } taken)
        {
            NoteShared(taken.Entry);
            return TakenBy(taken.Entry);
        }
        var now = await ReadHeld(record.Local.Id).ConfigureAwait(false);
        if (now is null && to is null)
        {
            // somebody else removed it first: it is gone, which is what was asked
            Applied(record.Local, null, record.Entry);
            return new CorrectionAnswer(CorrectionOutcome.Done);
        }
        if (now is null || now.UpdateTime != record.UpdateTime) return new CorrectionAnswer(CorrectionOutcome.Changed);
        if (no.Status == HttpStatusCode.Forbidden) return new CorrectionAnswer(CorrectionOutcome.Refused, NotAllowed);
        // the card is as it was, so a condition that failed was a replacement's: one was changed or removed meanwhile
        return Text(no.Body?["error"]?["status"]) is "FAILED_PRECONDITION" or "ABORTED" or "NOT_FOUND" or "ALREADY_EXISTS"
            ? new CorrectionAnswer(CorrectionOutcome.Changed)
            : new CorrectionAnswer(CorrectionOutcome.Refused, Refusal(no) + NothingChanged);
    }

    /// <summary>The change was sent and no answer came back. Look whether it was made, and say so when even that cannot be told.</summary>
    private async Task<CorrectionAnswer> AfterSilence(IssuedRecord record, RegisterEntry? to, string stamp, SavedSignIn who, string why)
    {
        try
        {
            var id = record.Local.Id;
            var old = await ReadHeld(id).ConfigureAwait(false);
            if (old is not null && old.UpdateTime == record.UpdateTime) return new CorrectionAnswer(CorrectionOutcome.Refused, why + NothingChanged);
            var there = to is null || to.Id == id ? old : await ReadHeld(to.Id).ConfigureAwait(false);
            var made = to is null ? old is null
                : to.Id == id ? old is not null && Value(old.Fields[RegisterFields.EditedAt]) == stamp && Value(old.Fields[RegisterFields.EditedBy]) == who.Uid
                : old is null && there?.Entry == InRegister(to, record);
            if (!made) return new CorrectionAnswer(CorrectionOutcome.Changed);
            NoteEdits(id, null);
            if (to is not null) NoteEdits(to.Id, there?.Fields);
            Applied(record.Local, to, InRegister(to ?? record.Entry, record));
            return new CorrectionAnswer(CorrectionOutcome.Done);
        }
        catch (RegisterException)
        {
            return new CorrectionAnswer(CorrectionOutcome.Refused,
                why + $" It is not known whether the change to {record.Local.Id} was made. Once the register is in reach, press Check the register, then look at this ID again.");
        }
    }
}
