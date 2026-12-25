// Printing an issued ID again. The register keeps the words on a card (the
// name, the job, the number), so an issued ID can be shown and filled back
// into the form. It never keeps the photo or the signature: they are
// personal data, so each is taken again before the card is printed.
//
// One or several are printed again through the same print as a new card:
// the form is filled from the first, the operator adds the photo and the
// signature, and "Add another" goes on to the next instead of a blank form.
// Each is issued as a replacement for its number when the print is saved.

using System.Globalization;

namespace IdMaker.Core;

/// <summary>An issued ID as Issued IDs shows it: its card as far as the register knows it, and how to print it again.</summary>
/// <param name="Card">The front with the words, the number and its QR, and no photo or signature.</param>
/// <param name="Edits">What was corrected on it, newest first, with the old and the new words; "" when nothing was.</param>
/// <param name="ReprintEnabled">False when it is already waiting in this print.</param>
/// <param name="ChangeShown">Edit and Remove are offered: not while it is being edited.</param>
/// <param name="ChangeEnabled">False while it is in this print, or an answer is awaited.</param>
public sealed record IssuedPreview(
    string Id, string Name, string Title, string IssuedOn, CardData Card, string Says,
    string Note, string ReprintTitle, bool ReprintEnabled, string ReprintNote,
    string EditTitle, string RemoveTitle, bool ChangeShown, bool ChangeEnabled, string Edits);

/// <summary>The line over the form while an issued ID is being printed again.</summary>
/// <param name="SkipTitle">The button that leaves the person on screen out, named for where it goes.</param>
/// <param name="SkipAsks">What to ask before leaving them out, or "" when nothing added for them would be lost.</param>
public sealed record ReprintView(bool Shown, string Head, string Note, bool HeadIsWarning, string SkipTitle, string SkipAsks);

public sealed partial class Session
{
    // the people still to be printed again, after the one on screen, in the order they were listed
    private readonly List<RegisterEntry> _reprints = new();
    private readonly HashSet<string> _issuedTicked = new(StringComparer.Ordinal);

    /// <summary>The issued ID the card on screen prints again, or null for a new card.</summary>
    public RegisterEntry? ReprintOf { get; private set; }

    /// <summary>Who is still to be printed again after the card on screen.</summary>
    public IReadOnlyList<RegisterEntry> ReprintsWaiting => _reprints;

    /// <summary>The issued ID whose card Issued IDs shows, by its number; null for none.</summary>
    public string? IssuedShown { get; private set; }

    /// <summary>The issued IDs ticked in Issued IDs, to be printed again together.</summary>
    public IReadOnlyCollection<string> IssuedTicked => _issuedTicked;

    /// <summary>What is typed in the search box over the issued IDs.</summary>
    public string IssuedSearch { get; private set; } = "";

    public void SearchIssued(string text) => IssuedSearch = text;

    /// <summary>
    /// Does this issued ID answer the search? Every word typed is somewhere
    /// in its number, name or job, whatever the capitals and accents.
    /// </summary>
    internal bool IssuedFound(RegisterEntry e) =>
        IssuedSearch.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word =>
            CultureInfo.InvariantCulture.CompareInfo.IndexOf($"{e.Id} {e.Name} {e.Title}", word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    /// <summary>
    /// Read the shared register again, for Issued IDs just opened: IDs issued
    /// or corrected on another computer since the app started are listed too.
    /// </summary>
    public async Task RefreshIssued()
    {
        if (!_register.Shared || !_register.SignedIn) return;
        await _register.LoadIndex(force: true);
        RefreshDuplicate();
        Changed?.Invoke();
    }

    /// <summary>Show this issued ID's card, or put it away if it is the one showing.</summary>
    public void ShowIssued(string id)
    {
        // one is being read or written: what is on screen stays until the answer is in
        if (IssuedBusy) return;
        PutAwayCorrection();
        IssuedShown = IssuedShown == id ? null : id;
    }

    public void TickIssued(string id, bool on)
    {
        if (on) _issuedTicked.Add(id);
        else _issuedTicked.Remove(id);
    }

    /// <summary>
    /// The front of an issued ID as the register knows it: the name, the job
    /// and the number (with its QR) where they print, and the photo and the
    /// signature left empty, as they are not kept.
    /// </summary>
    public static CardData PreviewCard(RegisterEntry e) => new(
        e.Name.Length > 0 ? e.Name : Naming.ComposeName(new NameParts(e.Last, e.First, e.Middle, e.Suffix)),
        e.Title.Length > 0 ? e.Title : Naming.ComposeTitle(e.Role1, e.Role2),
        e.Year, e.Seq, null, null, null);

    /// <summary>Print the issued ID being shown again. False when there is none, or it is already in this print.</summary>
    public bool ReprintShown() => IssuedShown is { } id && Issued(id) is { } e && StartReprint(new[] { e });

    /// <summary>Print the ticked issued IDs again, one after another, in the order they are listed.</summary>
    public bool ReprintTicked() => StartReprint(_register.Issued().Where(e => _issuedTicked.Contains(e.Id)).ToList());

    private RegisterEntry? Issued(string id) => _register.Issued().FirstOrDefault(e => e.Id == id);

    private bool Queued(string id) => Queue.Any(q => q.Id == id);

    /// <summary>
    /// Start printing these issued IDs again: the card on screen is put
    /// aside (the cards already in this print are kept), the form is filled
    /// from the first, and the rest wait their turn. Somebody already in
    /// this print, or listed twice, is printed once. False when nobody is left.
    /// </summary>
    public bool StartReprint(IReadOnlyList<RegisterEntry> entries)
    {
        var people = entries.Where(e => !Queued(e.Id)).DistinctBy(e => e.Id).ToList();
        if (people.Count == 0 || IssuedBusy) return false;
        PutAwayCorrection();
        ClearCard(keepQueue: true);
        _reprints.Clear();
        _reprints.AddRange(people.Skip(1));
        _issuedTicked.Clear();
        IssuedShown = null;
        FillFrom(people[0]);
        return true;
    }

    /// <summary>
    /// Fill the form from an issued ID, as a replacement for its number, and
    /// open the first step that still needs something: the photo, for an ID
    /// the register knows all of. One issued before the form asked for each
    /// part (a name in one piece, no kind) stops at what is missing.
    /// </summary>
    private void FillFrom(RegisterEntry e)
    {
        ReprintOf = e;
        FillWords(e);
        // after the number: a number set anew is a new card until it is said to be a replacement
        Reissue = true;
        // what the register filled in counts as answered; what it lacked is asked for as on a new card
        foreach (var (field, value) in new[]
                 {
                     (Field.Last, Last), (Field.First, First), (Field.Middle, Middle), (Field.Suffix, Suffix),
                     (Field.Kind, Kind), (Field.Title, Role1.Value), (Field.Title2, Role2Value), (Field.Seq, Seq),
                 })
        {
            if (value.Length > 0) Touched.Add(field);
        }
        GoStep((int)Step.Photo);
    }

    /// <summary>The words and the number of an issued ID, put on the form as they were typed.</summary>
    private void FillWords(RegisterEntry e)
    {
        Last = e.Last;
        First = e.First;
        Middle = e.Middle;
        Suffix = e.Suffix;
        Kind = PersonKind.Parse(e.Kind);
        // a card issued before the job was kept in parts has its whole title as the job
        SetRole(Role1, e.Role1.Length > 0 ? e.Role1 : e.Role2.Length == 0 ? e.Title : "");
        ShowRole2 = e.Role2.Length > 0;
        SetRole(Role2, e.Role2);
        Year = e.Year;
        Seq = e.Seq.ToString(CultureInfo.InvariantCulture);
        RefreshDuplicate();
    }

    // A title on this computer's list is picked; any other is typed under "Other…", as it was when the card was made.
    private void SetRole(RoleChoice role, string value)
    {
        role.Clear();
        if (value.Length == 0) return;
        var listed = TitleOptions().FirstOrDefault(t => Naming.SameText(t, value));
        if (listed is not null) role.Pick = listed;
        else
        {
            role.Pick = RoleChoice.Other;
            role.Custom = value;
        }
    }

    /// <summary>Go on to the next person waiting to be printed again. False when nobody is waiting.</summary>
    private bool FillNext()
    {
        if (_reprints.Count == 0) return false;
        var next = _reprints[0];
        _reprints.RemoveAt(0);
        FillFrom(next);
        return true;
    }

    /// <summary>
    /// Leave the person on screen out: on to the next one waiting, else back
    /// to the cards already in this print, else a blank form.
    /// </summary>
    public void SkipReprint()
    {
        if (ReprintOf is null) return;
        if (_reprints.Count > 0)
        {
            ClearCard(keepQueue: true);
            FillNext();
        }
        else if (Queue.Count > 0) CancelAdding();
        else NewId();
    }

    /// <summary>The form's number is still the issued ID's: it is printed again, not made anew.</summary>
    public bool StillReprinting => ReprintOf is { } e && Year == e.Year && SeqNumber == e.Seq;
}

public sealed partial record Screen
{
    private static ReprintView ReprintLine(Session s, bool onCheck, bool saved)
    {
        // once the print is saved the card has been issued: there is nothing to say about it being printed again
        if (s.ReprintOf is not { } e || (onCheck && saved)) return new ReprintView(false, "", "", false, "", "");
        var waiting = s.ReprintsWaiting.Count;
        var same = s.StillReprinting;
        var head = same ? $"Printing {e.Id} again, for {e.Name}."
            // a number typed over it makes a new card, and the register will hold two for this person
            : $"The number was changed, so this is a new ID, not {e.Id} printed again.";
        var then = waiting == 0 ? ""
            : onCheck ? $" {waiting} more to print again. Go on to the next before saving, so they all print on this sheet."
            : $" {waiting} more after this one.";
        var note = (onCheck ? "" : "The photo and signature are not kept, so take them again.") + then;
        var skip = waiting > 0 ? $"Skip to {s.ReprintsWaiting[0].Name}"
            : s.Queue.Count > 0 ? "Leave this person out"
            : "Stop printing this again";
        var asks = s.Photo is null && s.Signature is null ? ""
            : $"Leave {e.Name} out? The photo and signature added for them are discarded.";
        return new ReprintView(true, head, note.Trim(), !same, skip, asks);
    }

    private static IssuedPreview? IssuedCard(Session s, IReadOnlyList<RegisterEntry> all)
    {
        if (s.IssuedShown is not { } id || all.FirstOrDefault(e => e.Id == id) is not { } e) return null;
        var queued = s.Queue.Any(q => q.Id == e.Id);
        var editing = s.Correcting is not null;
        return new IssuedPreview(
            e.Id, e.Name, e.Title, e.IssuedOn, Session.PreviewCard(e),
            Says: $"The front of {e.Id}, for {e.Name}, without the photo and the signature",
            Note: "The photo and signature are not kept. They are taken again when it is printed again.",
            ReprintTitle: "Print again",
            ReprintEnabled: !queued && !editing && !s.IssuedBusy,
            ReprintNote: queued ? "Already waiting in this print." : editing ? "Save or cancel the changes first." : s.InThisPrint(e.Id),
            EditTitle: "Edit",
            RemoveTitle: "Remove",
            ChangeShown: !editing,
            ChangeEnabled: !s.IssuedBusy && s.InThisPrint(e.Id).Length == 0,
            Edits: EditsTold(s.Register.EditsOf(e.Id)));
    }

    /// <summary>What the button under the list says that prints the ticked IDs again; "" while none is ticked.</summary>
    public static string ReprintTickedTitle(int ticked) =>
        ticked == 0 ? "" : ticked == 1 ? "Print the ticked ID again" : $"Print the {ticked} ticked IDs again";
}
