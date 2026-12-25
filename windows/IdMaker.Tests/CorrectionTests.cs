// Correcting and removing an issued ID: held to the form's own rules, made
// in the shared register or not at all, never over somebody else's change,
// and in the outbox alone while a card is known never to have been sent.

using System.Net;
using System.Text.Json.Nodes;
using IdMaker.Core;

namespace IdMaker.Tests;

public class CorrectionTests
{
    private static readonly ScreenInput Windows = new(HostPlatform.Windows) { Loaded = true, Tool = ToolKey.Register };
    private const string ListUrl = "https://firestore.googleapis.com/v1/projects/demo-idmaker/databases/(default)/documents/keystone/apg/idreg";

    private static RegisterEntry Issued(int seq, string last, string first, string role1 = "HR Associate", string role2 = "", string kind = PersonKind.Employee, bool replacement = false, string at = "2026-11-17T01:30:00.000Z")
    {
        var parts = new NameParts(last, first);
        return RegisterEntry.Issue(2026, seq, Naming.ComposeName(parts), Naming.ComposeTitle(role1, role2), parts, role1, role2, kind, replacement, default) with { IssuedAt = at };
    }

    private static readonly RegisterEntry Ana = Issued(124, "Reyes", "Anna");

    private static RegisterView View(Session s) => Screen.From(s, Windows).Register ?? throw new Xunit.Sdk.XunitException("Issued IDs is not open.");
    private static CorrectionView Boxes(Session s) => View(s).Correction ?? throw new Xunit.Sdk.XunitException($"Nothing is being corrected: {s.IssuedSays}");

    /// <summary>A computer signed in to the pretend register, with these cards issued on it and written there.</summary>
    private static async Task<(FakeFirebase Firebase, MemoryStore Store, Register Register, Session Session)> WithShared(params RegisterEntry[] cards)
    {
        var firebase = new FakeFirebase();
        var store = new MemoryStore();
        var register = await Make.SignedIn(firebase, store);
        foreach (var card in cards)
        {
            register.Record(card);
            Assert.Equal(SharedOutcome.Sent, (await register.RecordShared(card)).Outcome);
        }
        Assert.True(await register.LoadIndex());
        return (firebase, store, register, Make.Session(register, store));
    }

    /// <summary>The same with the register out of reach when the cards were issued: they wait, never sent.</summary>
    private static async Task<(FakeFirebase Firebase, MemoryStore Store, Register Register, Session Session)> WithWaiting(params RegisterEntry[] cards)
    {
        var (firebase, store, register, session) = await WithShared();
        firebase.Offline = true;
        foreach (var card in cards)
        {
            register.Record(card);
            Assert.Equal(SharedOutcome.Waiting, (await register.RecordShared(card)).Outcome);
        }
        firebase.Requests.Clear();
        return (firebase, store, register, session);
    }

    private static async Task Edit(Session s, RegisterEntry card)
    {
        if (s.IssuedShown != card.Id) s.ShowIssued(card.Id);
        await s.EditIssued();
    }

    private static async Task Remove(Session s, RegisterEntry card)
    {
        if (s.IssuedShown != card.Id) s.ShowIssued(card.Id);
        Assert.NotEqual("", s.RemoveIssuedAsks());
        await s.RemoveIssued();
    }

    private static string Value(JsonObject doc, string name) => (doc[name]?["stringValue"] ?? doc[name]?["integerValue"])?.ToString() ?? "";

    /* ---- issued on another computer ------------------------------- */

    /// <summary>A second computer, signed in to the same register, with nothing on its own list.</summary>
    private static async Task<(Register Register, Session Session)> AnotherComputer(FakeFirebase firebase)
    {
        var store = new MemoryStore();
        var register = await Make.SignedIn(firebase, store);
        Assert.True(await register.LoadIndex());
        return (register, Make.Session(register, store));
    }

    [Fact]
    public async Task An_id_issued_on_another_computer_is_listed_found_and_corrected()
    {
        var (firebase, _, _, _) = await WithShared(Ana);
        var (register, s) = await AnotherComputer(firebase);
        Assert.Empty(register.All());
        Assert.Equal(Ana.Id, Assert.Single(View(s).Rows).Id);
        Assert.Equal("Cards issued on every computer, latest first.", View(s).Note);
        s.SearchIssued("réyes");
        Assert.Single(View(s).Rows);

        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Maria");
        Assert.Null(await s.SaveCorrection());

        Assert.StartsWith("Saved.", s.IssuedSays);
        Assert.Equal("Maria", Value(firebase.Docs[Ana.Id], "first"));
        Assert.StartsWith("Maria", Assert.Single(View(s).Rows).Detail);
        Assert.Empty(register.All());       // correcting it does not make it this computer's card
    }

    [Fact]
    public async Task An_id_issued_on_another_computer_is_given_another_number_and_removed()
    {
        var (firebase, _, _, _) = await WithShared(Ana);
        var (register, s) = await AnotherComputer(firebase);
        await Edit(s, Ana);
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());
        Assert.Equal("APG-2026-130", Assert.Single(firebase.Docs).Key);
        Assert.Equal("APG-2026-130", Assert.Single(View(s).Rows).Id);

        Assert.NotEqual("", s.RemoveIssuedAsks());
        await s.RemoveIssued();
        Assert.Equal("Removed. APG-2026-130 is free again.", s.IssuedSays);
        Assert.Empty(firebase.Docs);
        Assert.Empty(View(s).Rows);
        Assert.Empty(register.All());
    }

    [Fact]
    public async Task An_id_removed_elsewhere_after_it_was_listed_cannot_be_edited_here()
    {
        var (firebase, _, _, first) = await WithShared(Ana);
        var (register, s) = await AnotherComputer(firebase);
        await Remove(first, Ana);

        await Edit(s, Ana);

        Assert.Null(View(s).Correction);
        Assert.Contains("no longer in the shared register", s.IssuedSays);
        Assert.Empty(View(s).Rows);
        Assert.Empty(register.All());
    }

    [Fact]
    public async Task An_id_issued_on_another_computer_is_printed_again_here()
    {
        var (firebase, _, _, _) = await WithShared(Ana);
        var (_, s) = await AnotherComputer(firebase);
        s.TickIssued(Ana.Id, true);
        Assert.True(s.ReprintTicked());
        Assert.Equal((Ana.Last, Ana.First, true), (s.Last, s.First, s.Reissue));
    }

    [Fact]
    public async Task Opening_issued_ids_brings_what_other_computers_issued_and_corrected()
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        var (elsewhere, other) = await AnotherComputer(firebase);
        await Edit(other, Ana);
        other.SetCorrection(Field.First, "Maria");
        Assert.Null(await other.SaveCorrection());
        var ben = Issued(125, "Cruz", "Ben");
        elsewhere.Record(ben);
        Assert.Equal(SharedOutcome.Sent, (await elsewhere.RecordShared(ben)).Outcome);

        await s.RefreshIssued();

        Assert.Equal(new[] { "APG-2026-124", "APG-2026-125" }, View(s).Rows.Select(r => r.Id).Order());
        // this computer's own card says what it was corrected to, so it is not printed again as it was
        Assert.StartsWith("Maria", Assert.Single(register.All()).Name);
    }

    /* ---- what was changed ------------------------------------------ */

    [Fact]
    public async Task Each_correction_is_told_with_what_it_said_before_and_after_on_every_computer()
    {
        var (firebase, _, _, s) = await WithShared(Ana);
        s.ShowIssued(Ana.Id);
        Assert.Equal("", View(s).Preview!.Edits);
        await s.EditIssued();
        s.SetCorrection(Field.First, "Maria");
        s.SetCorrection(Field.Kind, PersonKind.Intern);
        Assert.Null(await s.SaveCorrection());
        Assert.EndsWith($", by {FakeFirebase.Email}\nFirst name: Anna → Maria\nThis ID is for: Employee → Intern", View(s).Preview!.Edits);

        // another number: the card's corrections go with it, and the newest is told first
        await s.EditIssued();
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());

        var (_, other) = await AnotherComputer(firebase);
        other.ShowIssued("APG-2026-130");
        var told = View(other).Preview!.Edits.Split("\n\n");
        Assert.Equal(2, told.Length);
        Assert.EndsWith("\nNumber: APG-2026-124 → APG-2026-130", told[0]);
        Assert.EndsWith("\nFirst name: Anna → Maria\nThis ID is for: Employee → Intern", told[1]);
        Assert.Equal(View(s).Preview!.Edits, View(other).Preview!.Edits);

        // gone with the card: the number's next holder starts with none
        await other.RemoveIssued();
        firebase.Put(Ana with { Id = "APG-2026-130", Seq = 130 });
        await s.RefreshIssued();
        Assert.Equal("", View(s).Preview!.Edits);
    }

    [Fact]
    public async Task A_correction_from_before_the_old_words_were_kept_says_so()
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        firebase.Docs[Ana.Id]["editedBy"] = new JsonObject { ["stringValue"] = "uid-someone-else" };
        firebase.Docs[Ana.Id]["editedAt"] = new JsonObject { ["stringValue"] = "2026-12-24T16:30:00.000Z" };
        Assert.True(await register.LoadIndex(force: true));
        s.ShowIssued(Ana.Id);
        Assert.EndsWith("\nWhat it said before was not kept.", View(s).Preview!.Edits);
    }

    [Fact]
    public void A_card_kept_in_one_piece_tells_its_whole_name_and_title()
    {
        var told = Screen.EditsTold(new[] { new IssuedEdit("2026-12-25T03:00:00.000Z", "", new IssuedChange[]
        {
            new("name", "Ana Reyes", "Maria Reyes"), new("last", "", "Reyes"), new("first", "", "Maria"),
            new("title", "Clerk", "Driver"), new("role1", "", "Driver"), new("kind", "", "employee"),
        }) });
        Assert.EndsWith("\nName: Ana Reyes → Maria Reyes\nJob title: Clerk → Driver\nThis ID is for: (blank) → Employee", told);
    }

    /* ---- on this computer only ------------------------------------ */

    [Fact]
    public async Task An_id_on_this_computer_only_is_corrected_here()
    {
        var register = Make.LocalRegister();
        register.Record(Ana);
        var s = Make.Session(register);
        s.ShowIssued(Ana.Id);
        var preview = View(s).Preview!;
        Assert.Equal(("Edit", "Remove", true, true), (preview.EditTitle, preview.RemoveTitle, preview.ChangeShown, preview.ChangeEnabled));
        Assert.Null(View(s).Correction);

        await s.EditIssued();
        var boxes = Boxes(s);
        Assert.Equal(("Reyes", "Anna", "", ""), (boxes.Last, boxes.First, boxes.Middle, boxes.Suffix));
        Assert.Equal((PersonKind.Employee, "HR Associate", "", 2026, "124"), (boxes.Kind, boxes.Title, boxes.Title2, boxes.Year, boxes.Seq));
        // its own number is not a duplicate of itself, and Print again waits for the edit to end
        Assert.False(boxes.NumberLineIsError);
        Assert.False(View(s).Preview!.ReprintEnabled);
        Assert.False(View(s).Preview!.ChangeShown);

        s.SetCorrection(Field.First, "ana");
        s.SetCorrection(Field.Middle, "Santos");
        s.SetCorrection(Field.Kind, PersonKind.Intern);
        s.SetCorrection(Field.Title, "it associate");
        s.SetCorrection(Field.Title2, "Driver");
        Assert.Null(await s.SaveCorrection());

        var now = Assert.Single(register.All());
        Assert.Equal(Ana with { Name = "Ana S. Reyes", First = "Ana", Middle = "Santos", Kind = PersonKind.Intern, Title = "IT Associate / Driver", Role1 = "IT Associate", Role2 = "Driver" }, now);
        Assert.Null(View(s).Correction);
        Assert.Equal("Ana S. Reyes", View(s).Preview!.Name);
        Assert.Contains("press Print again", View(s).IssuedSays);
        Assert.True(View(s).Preview!.ReprintEnabled);
        // the form being filled in was not touched
        Assert.False(s.StartedCard);
    }

    [Fact]
    public async Task What_is_typed_is_held_to_the_forms_own_rules()
    {
        var register = Make.LocalRegister();
        register.Record(Ana);
        register.Record(Issued(125, "Cruz", "Ben"));
        var s = Make.Session(register);
        await Edit(s, Ana);

        async Task<string> Stopped(Field box, string typed, Field at, Func<CorrectionView, string> says)
        {
            var before = Boxes(s);
            s.SetCorrection(box, typed);
            Assert.Equal(at, await s.SaveCorrection());
            var error = says(Boxes(s));
            s.SetCorrection(box, box switch { Field.Last => before.Last, Field.Title => before.Title, Field.Title2 => before.Title2, _ => before.Seq });
            return error;
        }

        Assert.Equal(Session.Required, await Stopped(Field.Last, " ", Field.Last, b => b.LastError));
        Assert.Contains("Invalid characters", await Stopped(Field.Last, "Reyes7", Field.Last, b => b.LastError));
        Assert.Contains("too long for the card", await Stopped(Field.Last, new string('W', 40), Field.NameFit, b => b.FitError));
        Assert.Equal(Session.Required, await Stopped(Field.Title, "", Field.Title, b => b.TitleError));
        Assert.Contains("Invalid characters", await Stopped(Field.Title, "HR <b>", Field.Title, b => b.TitleError));
        Assert.Contains("Same as the position above", await Stopped(Field.Title2, "HR Associate", Field.Title2, b => b.Title2Error));
        Assert.Equal(Session.Required, await Stopped(Field.Seq, "", Field.Seq, b => b.NumberLine));
        var taken = await Stopped(Field.Seq, "125", Field.Seq, b => b.NumberLine);
        Assert.Contains("already issued to Ben Cruz", taken);
        // there is no replacement box here to point at
        Assert.DoesNotContain("tick", taken);

        Assert.Equal(Ana, register.Find(2026, 124));
        s.SetCorrection(Field.Last, "Lost");
        s.CancelCorrection();
        Assert.Null(View(s).Correction);
        Assert.Equal(Ana, register.Find(2026, 124));

        // saved with nothing changed, it says so
        await s.EditIssued();
        Assert.Null(await s.SaveCorrection());
        Assert.Equal("Nothing was changed.", s.IssuedSays);
    }

    [Fact]
    public async Task An_id_from_before_the_form_kept_its_parts_is_completed_when_corrected()
    {
        var old = new RegisterEntry { Id = "APG-2019-009", Year = 2019, Seq = 9, Name = "Lito Ramos", Title = "Driver", IssuedAt = "2019-02-01T01:00:00.000Z" };
        var register = Make.LocalRegister();
        register.Record(old);
        var s = Make.Session(register);
        await Edit(s, old);
        Assert.Equal(("", "", "Driver", ""), (Boxes(s).Last, Boxes(s).First, Boxes(s).Title, Boxes(s).Kind));
        Assert.Contains(2019, Boxes(s).Years);
        Assert.Equal(Field.Last, await s.SaveCorrection());
        s.SetCorrection(Field.Last, "Ramos");
        s.SetCorrection(Field.First, "Lito");
        Assert.Equal(Field.Kind, await s.SaveCorrection());
        s.SetCorrection(Field.Kind, PersonKind.Employee);
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("Nothing printed on the card has changed", s.IssuedSays);
        Assert.Equal(("Ramos", "Lito", old.IssuedAt), (register.All()[0].Last, register.All()[0].First, register.All()[0].IssuedAt));
    }

    [Fact]
    public async Task An_id_on_this_computer_only_is_given_another_number_or_removed()
    {
        var register = Make.LocalRegister();
        register.Record(Ana);
        var s = Make.Session(register);
        s.TickIssued(Ana.Id, true);
        // the number box of the card being made says 124 is taken until it is not
        s.SetSeq("124");
        Assert.Contains("already issued", s.Problems()[Field.Seq]);

        await Edit(s, Ana);
        s.SetCorrection(Field.Seq, "7");
        s.SetCorrectionYear(2025);
        Assert.Null(await s.SaveCorrection());
        var moved = Assert.Single(register.All());
        Assert.Equal(("APG-2025-007", 2025, 7, Ana.IssuedAt), (moved.Id, moved.Year, moved.Seq, moved.IssuedAt));
        Assert.Contains("APG-2026-124 is now APG-2025-007, and APG-2026-124 is free again", s.IssuedSays);
        Assert.Equal("APG-2025-007", View(s).Preview!.Id);
        Assert.Empty(s.IssuedTicked);
        Assert.Equal("", s.Problems()[Field.Seq]);

        Assert.Contains("Remove APG-2025-007, Anna Reyes", s.RemoveIssuedAsks());
        Assert.Contains("free", s.RemoveIssuedAsks());
        await s.RemoveIssued();
        Assert.Empty(register.All());
        Assert.Null(View(s).Preview);
        // what became of it is still said, though its card has gone
        Assert.Equal("Removed. APG-2025-007 is free again.", View(s).IssuedSays);
        Assert.Equal("", s.RemoveIssuedAsks());
    }

    [Fact]
    public async Task An_id_in_this_print_is_not_changed_under_it()
    {
        var register = Make.LocalRegister();
        register.Record(Ana);
        var s = Make.Session(register);
        Assert.True(s.StartReprint(new[] { Ana }));
        s.ShowIssued(Ana.Id);
        Assert.False(View(s).Preview!.ChangeEnabled);
        await s.EditIssued();
        Assert.Null(View(s).Correction);
        await s.RemoveIssued();
        Assert.Contains("being printed again", s.IssuedSays);

        s.AcceptPhoto(Make.Photo());
        s.SetSignature(Session.ExampleSignature());
        Assert.True(s.AddAnother());
        await s.EditIssued();
        Assert.Contains("waiting in this print", s.IssuedSays);
        Assert.Equal(Ana, Assert.Single(register.All()));

        // and a number waiting in this print cannot be taken by a correction
        var ben = Issued(125, "Cruz", "Ben");
        register.Record(ben);
        await Edit(s, ben);
        s.SetCorrection(Field.Seq, "124");
        Assert.Equal(Field.Seq, await s.SaveCorrection());
        Assert.Contains("already waiting in this print", Boxes(s).NumberLine);
    }

    /* ---- in the shared register ------------------------------------ */

    [Fact]
    public async Task A_correction_is_the_whole_document_with_who_and_when_on_the_condition_it_is_as_it_was_read()
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        var before = Clone(firebase.Docs[Ana.Id]);
        var read = firebase.UpdateTime(Ana.Id);
        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Ana");
        s.SetCorrection(Field.Kind, PersonKind.Intern);
        Assert.Null(await s.SaveCorrection());

        var write = Assert.Single(JsonNode.Parse(firebase.LastChange)!["writes"]!.AsArray())!;
        Assert.Equal(FakeFirebase.Project.DocumentName(Ana.Id), write["update"]!["name"]!.ToString());
        Assert.Equal(read, write["currentDocument"]!["updateTime"]!.ToString());
        var doc = firebase.Docs[Ana.Id];
        var stamp = Value(doc, "editedAt");
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", stamp);
        // to the letter: what it was, the words put right, then who and when
        before["name"] = new JsonObject { ["stringValue"] = "Ana Reyes" };
        before["first"] = new JsonObject { ["stringValue"] = "Ana" };
        before["kind"] = new JsonObject { ["stringValue"] = "intern" };
        before["editedBy"] = new JsonObject { ["stringValue"] = FakeFirebase.Uid };
        before["editedAt"] = new JsonObject { ["stringValue"] = stamp };
        var edit = Assert.Single(doc["edits"]!["arrayValue"]!["values"]!.AsArray())!["mapValue"]!["fields"]!;
        Assert.Equal((stamp, FakeFirebase.Uid, FakeFirebase.Email), (Value(edit.AsObject(), "at"), Value(edit.AsObject(), "by"), Value(edit.AsObject(), "byEmail")));
        Assert.Equal("""{"name":{"stringValue":"Anna Reyes"},"first":{"stringValue":"Anna"},"kind":{"stringValue":"employee"}}""", edit["was"]!["mapValue"]!["fields"]!.ToJsonString());
        Assert.Equal("""{"name":{"stringValue":"Ana Reyes"},"first":{"stringValue":"Ana"},"kind":{"stringValue":"intern"}}""", edit["now"]!["mapValue"]!["fields"]!.ToJsonString());
        before["edits"] = doc["edits"]!.DeepClone();
        Assert.Equal(before.ToJsonString(), doc.ToJsonString());

        // this computer's list and the number check follow, and reading the register again reads the same
        Assert.Equal("Ana Reyes", Assert.Single(register.All()).Name);
        Assert.Equal("Ana Reyes", register.FindSharedNow(2026, 124).Entry!.Name);
        Assert.True(await register.LoadIndex(force: true));
        Assert.Equal("Ana Reyes", register.FindSharedNow(2026, 124).Entry!.Name);
        Assert.Contains("press Print again", s.IssuedSays);

        // and it can be corrected again
        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Anabel");
        Assert.Null(await s.SaveCorrection());
        Assert.Equal("Anabel Reyes", firebase.Get(Ana.Id)!.Name);
    }

    [Fact]
    public async Task Fields_that_were_not_there_stay_away_from_a_corrected_document()
    {
        var (firebase, _, register, s) = await WithShared();
        // from before byEmail and kind were kept
        var old = Ana with { Kind = "" };
        firebase.Put(old);
        register.Record(old);
        await Edit(s, old);
        s.SetCorrection(Field.Last, "Reyes");
        s.SetCorrection(Field.First, "Ana");
        s.SetCorrection(Field.Kind, PersonKind.Employee);
        Assert.Null(await s.SaveCorrection());
        Assert.False(firebase.Docs[old.Id].ContainsKey("byEmail"));
        Assert.Equal("uid-someone-else", Value(firebase.Docs[old.Id], "by"));
        Assert.Equal("employee", Value(firebase.Docs[old.Id], "kind"));
    }

    [Fact]
    public async Task Another_number_moves_the_card_and_its_replacements_in_one_commit()
    {
        var again = Ana with { IssuedAt = "2026-12-01T02:00:00.000Z", Replacement = true };
        var (firebase, _, register, s) = await WithShared(Ana, again);
        firebase.Docs[Ana.Id]["byEmail"] = new JsonObject { ["stringValue"] = "first@apg.test" };
        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Ana");
        Assert.Null(await s.SaveCorrection());      // corrected once first: the marks of that do not go to the new number
        await Edit(s, Ana);
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());

        Assert.Equal(new[] { "APG-2026-130", "APG-2026-130/replacements/20261201T020000000Z" }, firebase.Docs.Keys);
        var moved = firebase.Docs["APG-2026-130"];
        Assert.Equal(("APG-2026-130", "130", "Ana Reyes", Ana.IssuedAt), (Value(moved, "id"), Value(moved, "seq"), Value(moved, "name"), Value(moved, "issuedAt")));
        Assert.Equal((FakeFirebase.Uid, FakeFirebase.Email), (Value(moved, "by"), Value(moved, "byEmail")));
        Assert.All(firebase.Docs.Values, d => Assert.False(d.ContainsKey("editedBy") || d.ContainsKey("editedAt")));
        Assert.Equal("130", Value(firebase.Docs["APG-2026-130/replacements/20261201T020000000Z"], "seq"));
        // creates that must be new, then deletes of what was read
        var writes = JsonNode.Parse(firebase.LastChange)!["writes"]!.AsArray();
        Assert.Equal(new[] { true, true, false, false }, writes.Select(w => w!["update"] is not null));
        Assert.All(writes, w => Assert.NotNull(w!["currentDocument"]![w["update"] is not null ? "exists" : "updateTime"]));

        Assert.Null(register.FindSharedNow(2026, 124).Entry);
        Assert.Equal("Ana Reyes", register.FindSharedNow(2026, 130).Entry!.Name);
        Assert.Equal("APG-2026-130", Assert.Single(register.All()).Id);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_number_somebody_took_meanwhile_is_refused_and_says_whose_it_is(HttpStatusCode alreadyThere)
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        firebase.AlreadyThere = alreadyThere;
        // on another computer, after this one read the register
        firebase.Put(Issued(130, "dela Cruz", "Juan"));
        await Edit(s, Ana);
        s.SetCorrection(Field.Seq, "130");
        Assert.Equal(Field.Seq, await s.SaveCorrection());
        Assert.Contains("APG-2026-130 was already issued to Juan dela Cruz", s.IssuedSays);
        Assert.Equal(Tone.Error, s.IssuedSaysTone);
        Assert.Contains("already issued to Juan dela Cruz", Boxes(s).NumberLine);       // still open, to try another
        Assert.Equal(2, firebase.Docs.Count);
        Assert.Equal(Ana, Assert.Single(register.All()));
    }

    [Fact]
    public async Task Removing_deletes_the_card_and_its_replacements_and_frees_the_number()
    {
        var again = Ana with { IssuedAt = "2026-12-01T02:00:00.000Z", Replacement = true };
        var (firebase, _, register, s) = await WithShared(Ana, again);
        s.ShowIssued(Ana.Id);
        Assert.Contains("shared register too, with any replacement cards", s.RemoveIssuedAsks());
        await s.RemoveIssued();
        Assert.Empty(firebase.Docs);
        Assert.Empty(register.All());
        Assert.Null(register.FindSharedNow(2026, 124).Entry);
        s.SetSeq("124");
        Assert.Equal("", s.Problems()[Field.Seq]);
        // given out again, it is a new card and not a replacement
        Assert.Equal(SharedOutcome.Sent, (await register.RecordShared(Issued(124, "Cruz", "Ben"))).Outcome);
    }

    [Fact]
    public async Task What_somebody_else_changed_is_not_written_over()
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Ana");
        Correct(firebase, Ana.Id, "last", "Ramos", "Anna Ramos");
        Assert.Null(await s.SaveCorrection());

        Assert.Equal("Anna Ramos", firebase.Get(Ana.Id)!.Name);
        Assert.Contains("your changes were not saved", s.IssuedSays);
        // the boxes hold what it says now, and saving over that is a choice made knowing it
        Assert.Equal(("Ramos", "Anna"), (Boxes(s).Last, Boxes(s).First));
        Assert.Equal("Anna Ramos", register.All()[0].Name);
        s.SetCorrection(Field.First, "Ana");
        Assert.Null(await s.SaveCorrection());
        Assert.Equal("Ana Ramos", firebase.Get(Ana.Id)!.Name);
    }

    [Fact]
    public async Task What_somebody_else_changed_since_it_was_shown_is_not_removed_unseen()
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        Correct(firebase, Ana.Id, "last", "Ramos", "Anna Ramos");
        await Remove(s, Ana);
        Assert.Contains("changed on another computer", s.IssuedSays);
        Assert.Equal("Anna Ramos", View(s).Preview!.Name);
        Assert.Single(firebase.Docs);
        await Remove(s, Ana);
        Assert.Empty(firebase.Docs);
        Assert.Empty(register.All());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_id_removed_on_another_computer_is_not_brought_back(bool move)
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        await Edit(s, Ana);
        firebase.Docs.Clear();
        s.SetCorrection(Field.First, "Ana");
        if (move) s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());
        Assert.Empty(firebase.Docs);
        Assert.Contains("no longer in the shared register", s.IssuedSays);
        Assert.Equal(Ana, Assert.Single(register.All()));

        // opened again, it says so, and what is saved is kept here only
        await s.EditIssued();
        Assert.Contains("does not have this ID", Boxes(s).Note);
        s.SetCorrection(Field.First, "Ana");
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("on this computer only", s.IssuedSays);
        Assert.Empty(firebase.Docs);
        await s.RemoveIssued();
        Assert.Contains("did not have APG-2026-124", s.IssuedSays);
        Assert.Empty(register.All());
    }

    [Fact]
    public async Task A_register_that_takes_no_changes_is_never_mistaken_for_one_that_did()
    {
        var again = Ana with { IssuedAt = "2026-12-01T02:00:00.000Z", Replacement = true };
        var (firebase, _, register, s) = await WithShared(Ana, again);
        firebase.TakesChanges = false;
        var docs = firebase.Docs.ToDictionary(d => d.Key, d => d.Value.ToJsonString());
        void Untouched()
        {
            Assert.Contains("does not take changes to issued IDs yet, or this account may not make them", s.IssuedSays);
            Assert.Equal(Tone.Error, s.IssuedSaysTone);
            Assert.Equal(docs, firebase.Docs.ToDictionary(d => d.Key, d => d.Value.ToJsonString()));
            Assert.Equal(again, Assert.Single(register.All()));
        }

        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Ana");
        Assert.Null(await s.SaveCorrection());
        Untouched();
        Assert.Equal("Ana", Boxes(s).First);        // what was typed is still there
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());
        Untouched();
        s.CancelCorrection();
        await s.RemoveIssued();
        Untouched();
    }

    [Fact]
    public async Task Out_of_reach_or_signed_out_an_id_in_the_register_is_not_changed_and_nothing_is_kept_for_later()
    {
        var (firebase, store, register, s) = await WithShared(Ana);
        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Ana");
        firebase.Offline = true;
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("could not reach the shared register", s.IssuedSays);
        Assert.Contains("Nothing was changed", s.IssuedSays);
        s.CancelCorrection();
        await s.EditIssued();
        Assert.Null(View(s).Correction);
        Assert.Contains("could not reach the shared register", s.IssuedSays);
        await s.RemoveIssued();
        Assert.Contains("Nothing was changed", s.IssuedSays);

        firebase.Offline = false;
        s.SignOut();
        await s.EditIssued();
        Assert.Contains("Sign in under Issued IDs", s.IssuedSays);
        await s.RemoveIssued();
        Assert.Contains("Sign in under Issued IDs", s.IssuedSays);

        Assert.Equal(Ana, Assert.Single(register.All()));
        Assert.Null(store.Get("register-outbox"));
        Assert.Equal("Anna Reyes", firebase.Get(Ana.Id)!.Name);
        Assert.False(s.IssuedBusy);
    }

    [Theory]
    [InlineData("words")]
    [InlineData("number")]
    [InlineData("remove")]
    public async Task A_change_whose_answer_was_lost_is_looked_for(string what)
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        if (what == "remove")
        {
            firebase.LoseNextAnswer = true;
            await Remove(s, Ana);
            Assert.Contains("Removed.", s.IssuedSays);
            Assert.Empty(register.All());
            return;
        }
        await Edit(s, Ana);
        s.SetCorrection(what == "words" ? Field.First : Field.Seq, what == "words" ? "Ana" : "130");
        firebase.LoseNextAnswer = true;
        Assert.Null(await s.SaveCorrection());
        Assert.StartsWith("Saved.", s.IssuedSays);
        Assert.Equal(firebase.Docs.Keys.Single(), Assert.Single(register.All()).Id);
        Assert.Equal(firebase.Get(firebase.Docs.Keys.Single())!.Name, register.All()[0].Name);
    }

    [Fact]
    public async Task A_number_that_is_somebody_elses_in_the_register_is_not_this_card_to_change()
    {
        var (firebase, _, register, s) = await WithShared();
        // issued here offline; somebody else got there first
        firebase.Put(Issued(124, "dela Cruz", "Juan", at: "2026-11-17T01:00:00.000Z"));
        register.Record(Ana);
        Assert.Equal(SharedOutcome.Refused, (await register.RecordShared(Ana)).Outcome);

        await Edit(s, Ana);
        Assert.Null(View(s).Correction);
        Assert.Contains("belongs to Juan dela Cruz", s.IssuedSays);
        Assert.Contains("stays theirs", s.RemoveIssuedAsks());
        await s.RemoveIssued();
        Assert.Contains("still Juan dela Cruz’s", s.IssuedSays);
        Assert.Empty(register.All());
        Assert.Empty(register.Refused);
        Assert.Equal("Juan dela Cruz", firebase.Get(Ana.Id)!.Name);
        Assert.Equal("Juan dela Cruz", register.FindSharedNow(2026, 124).Entry!.Name);

        // the same when the refusal has long been put away
        register.Record(Ana);
        await Edit(s, Ana);
        Assert.Null(View(s).Correction);
        await s.RemoveIssued();
        Assert.Single(firebase.Docs);
    }

    [Fact]
    public async Task The_name_on_a_replacement_printed_since_is_the_one_shown_to_correct()
    {
        var married = Issued(124, "Cruz", "Anna", replacement: true, at: "2026-12-01T02:00:00.000Z");
        var (firebase, _, register, s) = await WithShared(Ana, married);
        await Edit(s, Ana);
        Assert.Equal("Cruz", Boxes(s).Last);
        s.SetCorrection(Field.First, "Ana");
        Assert.Null(await s.SaveCorrection());
        Assert.Equal("Ana Cruz", firebase.Get(Ana.Id)!.Name);
        Assert.Equal(Ana.IssuedAt, firebase.Get(Ana.Id)!.IssuedAt);     // still the first card's
        Assert.Equal(married.IssuedAt, register.All()[0].IssuedAt);     // still the replacement's

        // corrected after that card, on another computer: that is the later word
        Correct(firebase, Ana.Id, "last", "Santos", "Ana Santos", editedAt: "2099-01-01T00:00:00.000Z");
        await s.EditIssued();
        Assert.Equal("Santos", Boxes(s).Last);
        Assert.Contains("changed on another computer", Boxes(s).Note);
    }

    /* ---- waiting to be sent ----------------------------------------- */

    [Fact]
    public async Task A_card_that_was_never_sent_is_changed_in_the_outbox_with_nobody_asked()
    {
        var (firebase, store, register, s) = await WithWaiting(Ana, Issued(125, "Cruz", "Ben"));
        await Edit(s, Ana);
        Assert.Contains("not been written to the shared register yet", Boxes(s).Note);
        s.SetCorrection(Field.First, "Ana");
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("will be written with these words", s.IssuedSays);
        Assert.Empty(firebase.Requests);
        Assert.Equal(2, register.WaitingForShared);

        // the app is closed and opened again, still offline: it can still be changed
        var later = Make.SharedRegister(firebase, store);
        var s2 = Make.Session(later, store);
        var ben = Issued(125, "Cruz", "Ben");
        await Remove(s2, ben);
        Assert.Empty(firebase.Requests);
        Assert.Equal(1, later.WaitingForShared);

        // back in reach: what is written is what it says now, once, under the new number
        firebase.Offline = false;
        Assert.True((await later.SignIn(FakeFirebase.Email, FakeFirebase.Password)).Ok);
        Assert.Equal(0, await later.SendWaiting());
        Assert.Equal("APG-2026-130", Assert.Single(firebase.Docs).Key);
        Assert.Equal("Ana Reyes", firebase.Get("APG-2026-130")!.Name);
        Assert.Null(store.Get("register-outbox"));
        Assert.Null(store.Get("register-outbox-unsent"));
        Assert.Empty(later.Refused);
    }

    [Fact]
    public async Task A_first_card_and_its_replacement_both_waiting_change_together()
    {
        var again = Ana with { IssuedAt = "2026-12-01T02:00:00.000Z", Replacement = true };
        var (firebase, _, register, s) = await WithWaiting(Ana, again);
        await Edit(s, Ana);
        s.SetCorrection(Field.First, "Ana");
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());
        firebase.Offline = false;
        Assert.Equal(0, await register.SendWaiting());
        Assert.Equal(new[] { "APG-2026-130", "APG-2026-130/replacements/20261201T020000000Z" }, firebase.Docs.Keys);
        Assert.All(firebase.Docs.Values, d => Assert.Equal("Ana Reyes", Value(d, "name")));
    }

    [Fact]
    public async Task A_replacement_waiting_for_a_card_in_the_register_keeps_its_number_until_it_is_there()
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        firebase.Offline = true;
        var again = Ana with { IssuedAt = "2026-12-01T02:00:00.000Z", Replacement = true };
        register.Record(again);
        register.NoteShared(again);
        Assert.Equal(SharedOutcome.Waiting, (await register.RecordShared(again)).Outcome);

        await Edit(s, Ana);
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("Its number can be changed once it is there", s.IssuedSays);
        s.SetCorrection(Field.Seq, "124");
        s.SetCorrection(Field.First, "Ana");
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("The first card there keeps its own", s.IssuedSays);

        await s.RemoveIssued();
        Assert.Contains("The first card may still be there", s.IssuedSays);
        Assert.Equal(0, register.WaitingForShared);
        firebase.Offline = false;
        Assert.True(await register.LoadIndex());
        Assert.Equal("Anna Reyes", register.FindSharedNow(2026, 124).Entry!.Name);
        Assert.Single(firebase.Docs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_waiting_card_that_may_have_got_there_is_looked_for_before_it_is_changed(bool gotThere)
    {
        var (firebase, store, register, s) = await WithShared();
        register.Record(Ana);
        firebase.LoseNextAnswer = true;
        Assert.Equal(SharedOutcome.Waiting, (await register.RecordShared(Ana)).Outcome);
        if (!gotThere) firebase.Docs.Clear();

        // not without asking: the change would be made here, and the card there would keep the old words or number
        firebase.Offline = true;
        await Edit(s, Ana);
        Assert.Null(View(s).Correction);
        Assert.Contains("could not reach", s.IssuedSays);
        // offline again does not make it a card that was never sent
        Assert.Equal(1, await register.SendWaiting());
        await s.EditIssued();
        Assert.Null(View(s).Correction);

        firebase.Offline = false;
        await s.EditIssued();
        s.SetCorrection(Field.First, "Ana");
        s.SetCorrection(Field.Seq, "130");
        Assert.Null(await s.SaveCorrection());
        Assert.Equal(gotThere ? 0 : 1, register.WaitingForShared);
        Assert.Equal(0, await register.SendWaiting());
        Assert.Equal("APG-2026-130", Assert.Single(firebase.Docs).Key);
        Assert.Equal("Ana Reyes", firebase.Get("APG-2026-130")!.Name);
        Assert.Null(store.Get("register-outbox"));
    }

    [Fact]
    public async Task A_card_left_waiting_by_an_older_version_is_looked_for_first()
    {
        var (firebase, store, register, s) = await WithWaiting(Ana);
        store.Set("register-outbox-unsent", null);          // the older version wrote no such list
        await Edit(s, Ana);
        Assert.Null(View(s).Correction);
        Assert.NotEmpty(firebase.Requests);
        firebase.Offline = false;
        await s.EditIssued();
        Assert.Contains("not been written", Boxes(s).Note);
    }

    [Fact]
    public async Task A_card_on_its_way_is_not_changed_until_it_has_arrived()
    {
        var (firebase, _, register, s) = await WithWaiting(Ana);
        await Edit(s, Ana);                                  // opened while it waited…
        s.SetCorrection(Field.First, "Ana");
        firebase.Offline = false;
        var gate = new TaskCompletionSource();
        firebase.WriteGate = gate.Task;
        var sending = register.SendWaiting();               // …and now it is being sent
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("still being written", s.IssuedSays);
        Assert.Equal("Anna Reyes", register.All()[0].Name);
        gate.SetResult();
        Assert.Equal(0, await sending);

        // it is in the register now, not in the outbox: the change was for the card that waited, so it is read again
        Assert.Null(await s.SaveCorrection());
        Assert.Contains("changed since you opened it", s.IssuedSays);
        s.SetCorrection(Field.First, "Ana");
        Assert.Null(await s.SaveCorrection());
        Assert.Equal("Ana Reyes", firebase.Get(Ana.Id)!.Name);
        Assert.Equal("Ana Reyes", register.All()[0].Name);
    }

    [Fact]
    public async Task A_card_corrected_elsewhere_after_its_answer_was_lost_is_still_one_card()
    {
        var (firebase, _, register, _) = await WithShared();
        firebase.LoseNextAnswer = true;
        Assert.Equal(SharedOutcome.Waiting, (await register.RecordShared(Ana)).Outcome);
        Correct(firebase, Ana.Id, "first", "Ana", "Ana Reyes");
        Assert.Equal(0, await register.SendWaiting());
        Assert.Empty(register.Refused);
        Assert.Equal("Ana Reyes", firebase.Get(Ana.Id)!.Name);
    }

    [Fact]
    public async Task A_read_of_the_register_under_way_does_not_bring_back_what_was_changed()
    {
        var (firebase, _, register, s) = await WithShared(Ana);
        await Edit(s, Ana);
        s.SetCorrection(Field.Seq, "130");
        // the whole register is being read again when the change is made; its rows are from before it
        var gate = new TaskCompletionSource();
        firebase.ListGate = gate.Task;
        var before = firebase.Lists;
        var reading = register.LoadIndex(force: true);
        Assert.Null(await s.SaveCorrection());
        gate.SetResult();
        Assert.True(await reading);
        Assert.Equal(2, firebase.Lists - before);
        Assert.Null(register.FindSharedNow(2026, 124).Entry);
        Assert.NotNull(register.FindSharedNow(2026, 130).Entry);
    }

    // SAFETY: DeepClone of a JsonObject is a JsonObject.
    private static JsonObject Clone(JsonObject o) => (JsonObject)o.DeepClone();

    /// <summary>Somebody corrects a card on another computer.</summary>
    private static void Correct(FakeFirebase firebase, string id, string field, string value, string name, string editedAt = "2026-12-05T00:00:00.000Z")
    {
        var doc = Clone(firebase.Docs[id]);
        doc[field] = new JsonObject { ["stringValue"] = value };
        doc["name"] = new JsonObject { ["stringValue"] = name };
        doc["editedBy"] = new JsonObject { ["stringValue"] = "uid-back-office" };
        doc["editedAt"] = new JsonObject { ["stringValue"] = editedAt };
        firebase.Docs[id] = doc;
    }
}
