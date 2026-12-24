// Correcting an issued ID, and removing one, from Issued IDs.
//
// An issued ID used to be final: a misspelt name could only be put right by
// a card with another number. Now the words, who it is for and
// the number can be corrected, and an ID issued by mistake can be removed.
//
// The boxes are a form of their own (a second Session, never shown as one),
// so what may be written on a card, what fits it and whether a number is
// taken are asked of the very rules a new card is held to. The card already
// printed is not changed by any of this: Print again makes the new one.
//
// How the register is told is in RegisterEdit.cs.

namespace IdMaker.Core;

/// <summary>The boxes an issued ID is corrected in, and what each says.</summary>
/// <param name="Note">Said under the heading: what is particular about this one, or "".</param>
/// <param name="FitError">The name, or the job title, will not fit the card; "" when both do.</param>
/// <param name="NumberLine">Under the number: the error while there is one, otherwise how far the number was checked.</param>
/// <param name="Enabled">False while an answer is awaited.</param>
public sealed record CorrectionView(
    string Head, string Note,
    string Last, string First, string Middle, string Suffix,
    string LastError, string FirstError, string MiddleError, string SuffixError,
    string Kind, string KindError,
    string Title, string TitleError, string Title2, string Title2Error, string FitError,
    IReadOnlyList<int> Years, int Year, string Seq, string NumberLine, bool NumberLineIsError,
    bool Enabled, string SaveTitle, string CancelTitle);

public sealed partial class Session
{
    // on the form an issued ID is corrected in: the number that is its own, and so not a duplicate
    private string? _correcting;
    private IssuedRecord? _correctionOf;

    /// <summary>The form the shown issued ID is being corrected in, or null.</summary>
    internal Session? Correcting { get; private set; }

    /// <summary>An issued ID is being read, changed or removed: the answer is awaited.</summary>
    public bool IssuedBusy { get; private set; }

    /// <summary>What to tell the operator about the last thing asked of an issued ID, or "".</summary>
    public string IssuedSays { get; private set; } = "";
    public Tone IssuedSaysTone { get; private set; }

    private void Say(string text, Tone tone = Tone.Note)
    {
        IssuedSays = text;
        IssuedSaysTone = tone;
    }

    private void PutAwayCorrection()
    {
        Correcting = null;
        _correctionOf = null;
        Say("");
    }

    /// <summary>Why this issued ID may not be changed just now, or "": a card about to be printed for it carries the words it has.</summary>
    public string InThisPrint(string id) =>
        Queued(id) ? "Already waiting in this print."
        : ReprintOf?.Id == id || _reprints.Any(e => e.Id == id) || (Reissue && SeqNumber is { } seq && Naming.EmployeeId(Year, seq) == id)
            ? "It is being printed again. Finish that, or leave it out, before changing it."
            : "";

    /// <summary>The issued ID shown, when it may be changed now. When not, IssuedSays says why.</summary>
    private RegisterEntry? ToChange()
    {
        if (IssuedBusy || IssuedShown is not { } id || Issued(id) is not { } e) return null;
        Say(InThisPrint(id), Tone.Error);
        return IssuedSays.Length > 0 ? null : e;
    }

    // An answer is awaited: the window shows that, and lets go again whatever becomes of it.
    private async Task<T> Awaiting<T>(Task<T> asked)
    {
        IssuedBusy = true;
        Changed?.Invoke();
        try { return await asked; }
        finally { IssuedBusy = false; }
    }

    /// <summary>Open the issued ID shown for correcting, as the register holds it now.</summary>
    public async Task EditIssued()
    {
        if (Correcting is not null || ToChange() is not { } e) return;
        var (record, problem) = await Awaiting(_register.ReadIssued(e));
        if (record is null) Say(problem, Tone.Error);
        else if (record is { Held: HeldIn.SomebodyElses, Holder: { } holder })
            Say($"In the shared register {e.Id} belongs to {holder.Name}, so this card is a duplicate and cannot be corrected. "
                + "Take the card back, remove it here, and make it again with a number that is free.", Tone.Error);
        else OpenCorrection(record);
    }

    private void OpenCorrection(IssuedRecord record)
    {
        var form = new Session(_register, _titles, _settings, _now, _post) { _correcting = record.Local.Id };
        form.Changed += () => Changed?.Invoke();
        form.FillWords(record.Entry);
        _correctionOf = record;
        Correcting = form;
        KeepInStep();
    }

    /// <summary>The correcting form is held to this form's card design and to the numbers waiting in this print.</summary>
    private void KeepInStep()
    {
        if (Correcting is not { } form) return;
        form.Measurer = Measurer;
        form.Geometry = Geometry;
        form.Queue.Clear();
        form.Queue.AddRange(Queue);
    }

    /// <summary>What is wrong with each box; an empty string where nothing is.</summary>
    internal Dictionary<Field, string> CorrectionProblems()
    {
        KeepInStep();
        return Correcting?.Problems() ?? new Dictionary<Field, string>();
    }

    /// <summary>One of the boxes was typed in, or who the ID is for was picked (Field.Kind). The year has its own.</summary>
    public void SetCorrection(Field field, string value)
    {
        if (Correcting is not { } form || IssuedBusy) return;
        Say("");
        switch (field)
        {
            case Field.Last or Field.First or Field.Middle or Field.Suffix: form.SetNamePart(field, value); break;
            case Field.Kind: form.PickKind(value); break;
            case Field.Title:
                form.PickRole1(RoleChoice.Other);
                form.TypeRole1(value);
                break;
            case Field.Title2:
                if (value.Trim().Length == 0) { form.RemoveSecondRole(); break; }
                form.AddSecondRole();
                form.PickRole2(RoleChoice.Other);
                form.TypeRole2(value);
                break;
            case Field.Seq: form.SetSeq(value); break;
            default: throw new ArgumentOutOfRangeException(nameof(field));
        }
    }

    public void SetCorrectionYear(int year)
    {
        if (Correcting is not { } form || IssuedBusy) return;
        Say("");
        form.SetYear(year);
    }

    /// <summary>A name box was left: its capitals are tidied, as on the form.</summary>
    public void LeaveCorrection(Field field)
    {
        if (Correcting is { } form && !IssuedBusy && form.Touched.Contains(field)) form.LeaveNamePart(field);
    }

    /// <summary>Leave the issued ID as it was.</summary>
    public void CancelCorrection()
    {
        if (!IssuedBusy) PutAwayCorrection();
    }

    private static readonly Field[] Correctable =
        { Field.Last, Field.First, Field.Middle, Field.Suffix, Field.NameFit, Field.Kind, Field.Title, Field.Title2, Field.TitleFit, Field.Seq };

    /// <summary>
    /// Save what the boxes say as the issued ID's record. Returns the first
    /// field that stops it, for the cursor to go to, or null.
    /// </summary>
    public async Task<Field?> SaveCorrection()
    {
        if (Correcting is not { } form || _correctionOf is not { } record || ToChange() is null) return null;
        foreach (var part in new[] { Field.Last, Field.First, Field.Middle, Field.Suffix }) LeaveCorrection(part);
        // a title on the list is kept as the list spells it
        var (role1, role2) = (Naming.CollapseSpaces(form.Role1.Value), Naming.CollapseSpaces(form.Role2Value));
        form.SetRole(form.Role1, role1);
        form.SetRole(form.Role2, role2);
        foreach (var f in Correctable) form.Touched.Add(f);
        var problems = CorrectionProblems();
        if (Correctable.Where(f => problems[f].Length > 0).Select(f => (Field?)f).FirstOrDefault() is { } first) return first;

        var made = form.MakeEntry();
        var to = made with { IssuedAt = record.Entry.IssuedAt, Replacement = record.Entry.Replacement };
        if (to == record.Entry)
        {
            PutAwayCorrection();
            Say("Nothing was changed.");
            return null;
        }

        var answer = await Awaiting(_register.ChangeIssued(record, to));
        switch (answer.Outcome)
        {
            case CorrectionOutcome.Done:
                PutAwayCorrection();
                _issuedTicked.Remove(record.Local.Id);
                IssuedShown = to.Id;
                RefreshDuplicate();
                Say(Saved(record, to));
                break;
            case CorrectionOutcome.Changed:
                await ReadAgain(record);
                break;
            case CorrectionOutcome.Taken:
                // the register has said whose it is: the number box says so too
                form.RefreshDuplicate();
                RefreshDuplicate();
                Say(answer.Message, Tone.Error);
                return Field.Seq;
            default:
                Say(answer.Message, Tone.Error);
                break;
        }
        return null;
    }

    private static string Saved(IssuedRecord record, RegisterEntry to)
    {
        var from = record.Entry;
        var number = to.Id == record.Local.Id ? "Saved." : $"Saved. {record.Local.Id} is now {to.Id}, and {record.Local.Id} is free again.";
        var where = record switch
        {
            { NotInRegister: true } => " The shared register does not have this ID, so it was changed on this computer only.",
            { OnlyReplacementWaits: true } => " The replacement card is still waiting to be written to the shared register, and will be written with these words. The first card there keeps its own.",
            { Held: HeldIn.Waiting } => " It is still waiting to be written to the shared register, and will be written with these words.",
            _ => "",
        };
        var card = to.Name != from.Name || to.Title != from.Title || to.Id != record.Local.Id
            ? " The card already printed does not change: press Print again to make a new one, and take the old one back."
            : " Nothing printed on the card has changed.";
        return number + where + card;
    }

    /// <summary>Somebody changed it since it was opened: nothing of theirs is written over. The boxes are filled again with what it says now.</summary>
    private async Task ReadAgain(IssuedRecord before)
    {
        var id = before.Local.Id;
        PutAwayCorrection();
        var (now, problem) = Issued(id) is { } e ? await Awaiting(_register.ReadIssued(e)) : (null, "");
        RefreshDuplicate();
        if (now is not null && now.Held != HeldIn.SomebodyElses && (now.Held == HeldIn.Shared || now.Held == before.Held))
        {
            OpenCorrection(now);
            Say($"{id} was changed since you opened it, so your changes were not saved. The boxes now show what it says: make your changes again.", Tone.Warning);
        }
        else if (problem.Length > 0) Say($"{id} was changed since you opened it, so your changes were not saved. {problem}", Tone.Error);
        else Say(GoneFromRegister(id) + " Your changes were not saved.", Tone.Error);
    }

    private static string GoneFromRegister(string id) =>
        $"{id} is no longer in the shared register as this card: it was removed, or given another number, on another computer.";

    /// <summary>What to ask before the issued ID shown is removed, or "" when there is none to remove.</summary>
    public string RemoveIssuedAsks()
    {
        if (IssuedBusy || IssuedShown is not { } id || Issued(id) is not { } e) return "";
        var refused = _register.Refused.Any(r => r.Card.Id == e.Id && r.Card.IssuedAt == e.IssuedAt);
        return $"Remove {e.Id}, {e.Name}, from Issued IDs? This cannot be undone. "
            + (refused ? "The number belongs to somebody else in the shared register, and stays theirs."
                : (_register.Shared ? "It is taken out of the shared register too, with any replacement cards, for every computer. " : "")
                    + $"The number {e.Id} is then free, and can be given to somebody else.")
            + " Take the card back first.";
    }

    /// <summary>Remove the issued ID shown. The window has asked first (RemoveIssuedAsks).</summary>
    public async Task RemoveIssued()
    {
        if (ToChange() is not { } e) return;
        PutAwayCorrection();
        var (record, problem) = await Awaiting(_register.ReadIssued(e));
        if (record is null)
        {
            Say(problem, Tone.Error);
            return;
        }
        if (record.ChangedElsewhere)
        {
            Say($"{e.Id} was changed on another computer and now says what is shown here. It was not removed. Press Remove again if it should still go.", Tone.Warning);
            return;
        }
        var answer = await Awaiting(_register.RemoveIssued(record));
        RefreshDuplicate();
        switch (answer.Outcome)
        {
            case CorrectionOutcome.Done:
                IssuedShown = null;
                _issuedTicked.Remove(e.Id);
                Say(record switch
                {
                    { Held: HeldIn.SomebodyElses, Holder: { } holder } => $"Removed from this computer. {e.Id} is still {holder.Name}’s in the shared register.",
                    { OnlyReplacementWaits: true } => $"The replacement card for {e.Id} was removed before it was written to the shared register. The first card may still be there: if so, the number is still taken.",
                    { NotInRegister: true } => $"Removed from this computer. The shared register did not have {e.Id}.",
                    _ => $"Removed. {e.Id} is free again.",
                });
                break;
            case CorrectionOutcome.Changed:
                Say($"{e.Id} was changed while it was being removed, so it was left as it is. Look at it again, then press Remove if it should still go.", Tone.Warning);
                break;
            default:
                Say(answer.Message, Tone.Error);
                break;
        }
    }

    /// <summary>The issued ID being corrected, as it is named over its boxes.</summary>
    internal string CorrectionOf => _correctionOf is { } r ? $"{r.Local.Id}, {r.Entry.Name}" : "";

    internal string CorrectionNote => _correctionOf switch
    {
        { NotInRegister: true } => "The shared register does not have this ID: it was never sent from here, or it was removed or given another number on another computer. What you save is kept on this computer only.",
        { ChangedElsewhere: true } => "It was changed on another computer. This is what the shared register says now.",
        { Held: HeldIn.Waiting } => "It has not been written to the shared register yet, and will be written as you save it here.",
        _ => "",
    };
}

public sealed partial record Screen
{
    private static CorrectionView? CorrectionBoxes(Session s)
    {
        if (s.Correcting is not { } form) return null;
        var p = s.CorrectionProblems();
        // An error shows only once its box was touched, as on the form.
        string Shown(Field f) => form.Touched.Contains(f) ? p[f] : "";
        static string Typed(RoleChoice role) => role.IsOther ? role.Custom : role.Pick;
        var number = NumberStep(form, Shown(Field.Seq));
        return new CorrectionView(
            Head: $"Correct {s.CorrectionOf}", Note: s.CorrectionNote,
            form.Last, form.First, form.Middle, form.Suffix,
            Shown(Field.Last), Shown(Field.First), Shown(Field.Middle), Shown(Field.Suffix),
            form.Kind, Shown(Field.Kind),
            Typed(form.Role1), Shown(Field.Title), form.ShowRole2 ? Typed(form.Role2) : "", Shown(Field.Title2),
            FitError: string.Join(" ", new[] { p[Field.NameFit], p[Field.TitleFit] }.Where(t => t.Length > 0)),
            form.YearsOffered().ToList(), form.Year, form.Seq, number.Line, number.LineIsError,
            Enabled: !s.IssuedBusy,
            SaveTitle: s.IssuedBusy ? "Saving…" : "Save changes", CancelTitle: "Cancel");
    }
}
