// Printing an issued ID again: shown from Issued IDs, filled back into the
// form from what the register kept, with the photo and the signature taken
// again, and issued as a replacement for its number.

using IdMaker.Core;

namespace IdMaker.Tests;

public class ReprintTests
{
    private static readonly ScreenInput Windows = new(HostPlatform.Windows) { Loaded = true, Tool = ToolKey.Register };
    private static readonly DateTime Then = new(2026, 11, 3, 9, 0, 0);

    private static RegisterEntry Issued(int seq, string last, string first, string role1, string role2 = "", string kind = PersonKind.Employee, int year = 2026, string middle = "")
    {
        var parts = new NameParts(last, first, middle, "");
        return RegisterEntry.Issue(year, seq, Naming.ComposeName(parts), Naming.ComposeTitle(role1, role2), parts, role1, role2, kind, false, Then.AddMinutes(seq));
    }

    private static (Session S, Register R) WithIssued(params RegisterEntry[] entries)
    {
        var register = Make.LocalRegister();
        foreach (var e in entries) register.Record(e);
        return (Make.Session(register), register);
    }

    private static void TakeAgain(Session s)
    {
        s.AcceptPhoto(Make.Photo());
        s.SetSignature(Session.ExampleSignature());
        s.GoStep(Session.LastStep);
    }

    [Fact]
    public void An_issued_id_shows_its_card_with_the_words_and_without_the_photo_or_signature()
    {
        var ana = Issued(124, "Reyes", "Ana", "HR Associate", middle: "Santos");
        var (s, _) = WithIssued(ana);

        Assert.Null(Must(Screen.From(s, Windows).Register).Preview);
        s.ShowIssued(ana.Id);
        var view = Must(Screen.From(s, Windows).Register);
        var row = Assert.Single(view.Rows);
        Assert.True(row.Shown);
        Assert.Equal(ana.Id, row.Id);
        Assert.Contains("Its card is showing", row.Says);

        var preview = Must(view.Preview);
        Assert.Equal(ana.Id, preview.Id);
        Assert.Equal(ana.Name, preview.Card.Name);
        Assert.Equal("HR Associate", preview.Card.Title);
        Assert.Equal((2026, 124), (preview.Card.Year, preview.Card.Seq));
        // the register never had them: they are not on the preview
        Assert.Null(preview.Card.Photo);
        Assert.Null(preview.Card.Signature);
        Assert.Contains("photo and signature are not kept", preview.Note);
        Assert.Equal("Print again", preview.ReprintTitle);
        Assert.True(preview.ReprintEnabled);

        // pressed again, it is put away
        s.ShowIssued(ana.Id);
        Assert.Null(Must(Screen.From(s, Windows).Register).Preview);
    }

    [Fact]
    public void Print_again_fills_the_form_from_the_register_and_opens_the_photo()
    {
        var ana = Issued(124, "Reyes", "Ana", "HR Associate", middle: "Santos");
        var (s, register) = WithIssued(ana);
        s.ShowIssued(ana.Id);
        Assert.True(s.ReprintShown());

        Assert.Equal(("Reyes", "Ana", "Santos", ""), (s.Last, s.First, s.Middle, s.Suffix));
        Assert.Equal(PersonKind.Employee, s.Kind);
        Assert.Equal("HR Associate", s.Role1.Pick);
        Assert.False(s.ShowRole2);
        Assert.Equal((2026, "124"), (s.Year, s.Seq));
        Assert.True(s.Reissue);
        Assert.Equal(ana, s.ReprintOf);
        Assert.Null(s.IssuedShown);
        // the photo and the signature are taken again
        Assert.Null(s.Photo);
        Assert.Null(s.Signature);
        Assert.Equal((int)Step.Photo, s.StepIndex);
        var p = s.Problems();
        Assert.All(new[] { Field.Last, Field.First, Field.Kind, Field.Title, Field.Seq }, f => Assert.Equal("", p[f]));

        var screen = Screen.From(s, Windows);
        Assert.True(screen.Reprint.Shown);
        Assert.Equal($"Printing {ana.Id} again, for {ana.Name}.", screen.Reprint.Head);
        Assert.Equal("The photo and signature are not kept, so take them again.", screen.Reprint.Note);
        Assert.False(screen.Reprint.HeadIsWarning);
        Assert.Equal("Stop printing this again", screen.Reprint.SkipTitle);
        Assert.Contains("Replacement for " + ana.Id, screen.Number.Line);

        TakeAgain(s);
        Assert.Equal(Session.LastStep, s.StepIndex);
        var card = Assert.Single(s.JobCards());
        Assert.Equal(ana.Id, card.Id);
        Assert.True(card.Entry.Replacement);

        // saved: the register holds the replacement under the same number
        var issued = Assert.Single(s.MarkIssued());
        Assert.True(issued.Replacement);
        Assert.Equal(ana.Id, Assert.Single(register.All()).Id);
        Assert.True(register.All()[0].Replacement);
    }

    [Fact]
    public void A_title_not_on_the_list_is_typed_under_other_and_a_second_role_comes_back()
    {
        var ben = Issued(31, "Cruz", "Ben", "Fleet Lead", "IT Associate");
        var (s, _) = WithIssued(ben);
        Assert.True(s.StartReprint(new[] { ben }));
        Assert.True(s.Role1.IsOther);
        Assert.Equal("Fleet Lead", s.Role1.Custom);
        Assert.True(s.ShowRole2);
        Assert.Equal("IT Associate", s.Role2.Pick);
        Assert.Equal(ben.Title, s.JobTitle);
        Assert.Equal((int)Step.Photo, s.StepIndex);
    }

    [Fact]
    public void An_id_from_before_the_form_kept_its_parts_stops_at_what_is_missing()
    {
        // a name in one piece and no kind: what the register has is kept, the rest is asked for
        var old = new RegisterEntry { Id = Naming.EmployeeId(2025, 9), Year = 2025, Seq = 9, Name = "Lito Ramos", Title = "Driver", IssuedAt = "2025-02-01T01:00:00.000Z" };
        var (s, _) = WithIssued(old);
        Assert.True(s.StartReprint(new[] { old }));
        Assert.Equal((int)Step.Name, s.StepIndex);
        Assert.True(s.Role1.IsOther);
        Assert.Equal("Driver", s.Role1.Custom);
        Assert.Equal("", s.Kind);
        Assert.Equal((2025, "9"), (s.Year, s.Seq));
        // the preview still has all it needs
        s.ShowIssued(old.Id);
        Assert.Equal("Lito Ramos", Must(Must(Screen.From(s, Windows).Register).Preview).Card.Name);
    }

    [Fact]
    public void An_id_from_years_ago_keeps_its_year_and_the_year_is_offered()
    {
        var old = Issued(5, "Lim", "Carla", "IT Associate", year: 2019);
        var (s, _) = WithIssued(old);
        Assert.DoesNotContain(2019, s.YearsOffered());
        Assert.True(s.StartReprint(new[] { old }));
        Assert.Equal(2019, s.Year);
        Assert.Equal(new[] { 2019, 2024, 2025, 2026, 2027 }, s.YearsOffered());
        Assert.Equal("", s.Problems()[Field.Seq]);
    }

    [Fact]
    public void Ticked_ids_are_printed_one_after_another_on_one_sheet()
    {
        var ana = Issued(1, "Reyes", "Ana", "HR Associate");
        var ben = Issued(2, "Cruz", "Ben", "IT Associate");
        var cara = Issued(3, "Lim", "Cara", "Marketing Associate");
        var (s, register) = WithIssued(ana, ben, cara);

        Assert.Equal("", Must(Screen.From(s, Windows).Register).ReprintTicked);
        s.TickIssued(ana.Id, true);
        Assert.Equal("Print the ticked ID again", Must(Screen.From(s, Windows).Register).ReprintTicked);
        s.TickIssued(cara.Id, true);
        var view = Must(Screen.From(s, Windows).Register);
        Assert.Equal("Print the 2 ticked IDs again", view.ReprintTicked);
        Assert.Equal(new[] { true, false, true }, view.Rows.Select(r => r.Ticked));    // newest first: Cara, Ben, Ana
        s.TickIssued(ben.Id, false);                                                     // unticking one never ticked is nothing

        Assert.True(s.ReprintTicked());
        Assert.Empty(s.IssuedTicked);
        // in the order they are listed: the newest first
        Assert.Equal(cara, s.ReprintOf);
        Assert.Equal(new[] { ana }, s.ReprintsWaiting);
        Assert.Equal("The photo and signature are not kept, so take them again. 1 more after this one.", Screen.From(s, Windows).Reprint.Note);
        Assert.Equal("Skip to " + ana.Name, Screen.From(s, Windows).Reprint.SkipTitle);

        TakeAgain(s);
        var check = Must(Screen.From(s, Windows).Check);
        Assert.Equal("Go on to " + ana.Name, check.AddAnotherTitle);
        Assert.Contains("1 more to print again", Screen.From(s, Windows).Reprint.Note);

        // "Add another" goes on to the next person, filled in, instead of a blank form
        Assert.True(s.AddAnother());
        Assert.Equal(ana, s.ReprintOf);
        Assert.Empty(s.ReprintsWaiting);
        Assert.Equal("Reyes", s.Last);
        Assert.Equal((int)Step.Photo, s.StepIndex);
        Assert.Single(s.Queue);

        TakeAgain(s);
        Assert.Equal("Add another ID to this print", Must(Screen.From(s, Windows).Check).AddAnotherTitle);
        var cards = s.JobCards();
        Assert.Equal(new[] { cara.Id, ana.Id }, cards.Select(c => c.Id));
        Assert.All(cards, c => Assert.True(c.Entry.Replacement));

        var issued = s.MarkIssued();
        Assert.Equal(2, issued.Count);
        Assert.All(register.All().Where(e => e.Id != ben.Id), e => Assert.True(e.Replacement));
        Assert.False(register.Find(2026, 2)!.Replacement);
    }

    [Fact]
    public void Skipping_goes_on_to_the_next_then_back_to_the_print_then_to_a_blank_form()
    {
        var ana = Issued(1, "Reyes", "Ana", "HR Associate");
        var ben = Issued(2, "Cruz", "Ben", "IT Associate");
        var cara = Issued(3, "Lim", "Cara", "Marketing Associate");
        var (s, _) = WithIssued(ana, ben, cara);

        // nothing else in the print: skipping the only one leaves a blank form
        Assert.True(s.StartReprint(new[] { ana }));
        s.SkipReprint();
        Assert.Null(s.ReprintOf);
        Assert.Equal("", s.Last);
        Assert.Equal((int)Step.Name, s.StepIndex);

        // with others waiting, the next is filled in
        Assert.True(s.StartReprint(new[] { cara, ben, ana }));
        s.SkipReprint();
        Assert.Equal(ben, s.ReprintOf);
        Assert.Equal(new[] { ana }, s.ReprintsWaiting);
        TakeAgain(s);
        s.AddAnother();
        Assert.Equal(ana, s.ReprintOf);
        Assert.Equal("Leave this person out", Screen.From(s, Windows).Reprint.SkipTitle);

        // the last one, with a card already in the print: back to the print
        s.SkipReprint();
        Assert.Null(s.ReprintOf);
        Assert.Equal(Session.LastStep, s.StepIndex);
        Assert.Equal(ben.Id, Assert.Single(s.Queue).Id);
    }

    [Fact]
    public void Stop_adding_ends_the_run_and_keeps_the_print()
    {
        var ana = Issued(1, "Reyes", "Ana", "HR Associate");
        var ben = Issued(2, "Cruz", "Ben", "IT Associate");
        var cara = Issued(3, "Lim", "Cara", "Marketing Associate");
        var (s, _) = WithIssued(ana, ben, cara);
        Assert.True(s.StartReprint(new[] { cara, ben, ana }));
        TakeAgain(s);
        s.AddAnother();
        s.CancelAdding();
        Assert.Null(s.ReprintOf);
        Assert.Empty(s.ReprintsWaiting);
        Assert.Equal(cara.Id, Assert.Single(s.Queue).Id);
        Assert.False(Screen.From(s, Windows).Reprint.Shown);
    }

    [Fact]
    public void Someone_already_in_the_print_is_not_printed_twice()
    {
        var ana = Issued(1, "Reyes", "Ana", "HR Associate");
        var ben = Issued(2, "Cruz", "Ben", "IT Associate");
        var (s, _) = WithIssued(ana, ben);
        Assert.True(s.StartReprint(new[] { ana }));
        TakeAgain(s);
        s.AddAnother();

        s.ShowIssued(ana.Id);
        var preview = Must(Must(Screen.From(s, Windows).Register).Preview);
        Assert.False(preview.ReprintEnabled);
        Assert.Equal("Already waiting in this print.", preview.ReprintNote);
        Assert.False(s.ReprintShown());

        // listed twice, and once already queued: Ben once, Ana not at all
        Assert.True(s.StartReprint(new[] { ana, ben, ben }));
        Assert.Equal(ben, s.ReprintOf);
        Assert.Empty(s.ReprintsWaiting);
        Assert.False(s.StartReprint(new[] { ana }));
    }

    [Fact]
    public void A_number_waiting_in_this_print_is_never_passed_as_a_replacement()
    {
        var ana = Issued(1, "Reyes", "Ana", "HR Associate");
        var (s, _) = WithIssued(ana);
        Assert.True(s.StartReprint(new[] { ana }));
        TakeAgain(s);
        s.AddAnother();
        // the same number again, ticked as a replacement: the card waiting in this print is not replaced
        Make.FillForm(s, "1");
        s.SetReissue(true);
        Assert.Contains("already waiting in this print", s.Problems()[Field.Seq]);
    }

    [Fact]
    public void A_number_typed_over_makes_a_new_card_and_says_so()
    {
        var ana = Issued(124, "Reyes", "Ana", "HR Associate");
        var (s, _) = WithIssued(ana);
        Assert.True(s.StartReprint(new[] { ana }));
        s.SetSeq("125");
        Assert.False(s.Reissue);
        Assert.False(s.StillReprinting);
        var line = Screen.From(s, Windows).Reprint;
        Assert.True(line.HeadIsWarning);
        Assert.Equal($"The number was changed, so this is a new ID, not {ana.Id} printed again.", line.Head);
        TakeAgain(s);
        Assert.False(Assert.Single(s.JobCards()).Entry.Replacement);
    }

    [Fact]
    public void Starting_again_puts_the_card_on_screen_aside_and_keeps_the_print()
    {
        var ana = Issued(1, "Reyes", "Ana", "HR Associate");
        var (s, _) = WithIssued(ana);
        Make.FillForm(s, "50");
        s.GoStep(Session.LastStep);
        s.AddAnother();
        s.SetNamePart(Field.Last, "Half-typed");
        Assert.True(s.StartReprint(new[] { ana }));
        Assert.Equal("Reyes", s.Last);
        Assert.Equal(Naming.EmployeeId(2026, 50), Assert.Single(s.Queue).Id);
        // a new ID, or the next print, forgets the run
        s.NewId();
        Assert.Null(s.ReprintOf);
        Assert.False(Screen.From(s, Windows).Reprint.Shown);
    }

    private static T Must<T>(T? value) where T : class => value ?? throw new Xunit.Sdk.XunitException($"Expected a {typeof(T).Name}.");
}
