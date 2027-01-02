// A batch: many cards from a list. Core checks the rows and says what became
// of each (Batch.RunAsync); this opens the files the rows name, makes the
// PDF and hands it over. Kept apart from the panel that shows it, so closing
// the panel neither stops a batch nor loses the files chosen.

using System.Runtime.Versioning;
using IdMaker.Core;

namespace IdMaker.Web.Platform;

[SupportedOSPlatform("browser")]
public sealed class BatchRun(Window window)
{
    private readonly Pictures _pictures = new();

    public ChosenFile? List { get; private set; }
    public List<ChosenFile> Photos { get; private set; } = new();
    public List<ChosenFile> Signatures { get; private set; } = new();
    public string Layout { get; set; } = Batch.LayoutDuplex;
    public string Paper { get; set; } = CardConfig.DefaultPaper;
    public bool Running { get; private set; }
    public string Status { get; set; } = "";
    public IReadOnlyList<BatchRowResult> Results { get; private set; } = Array.Empty<BatchRowResult>();
    public bool Ready => !Running && List is not null && Photos.Count > 0 && window.Loaded;

    // files chosen again take the place of the ones before, which are let go
    private static void Replace(IEnumerable<ChosenFile> old) { foreach (var f in old) Browser.ForgetFile(f.Id); }
    public void TakeList() { if (ChosenFile.From(Browser.TakeChosen("batch-list")) is [var file, ..]) { if (List is { } was) Replace([was]); List = file; } }
    public void TakePhotos() { if (ChosenFile.From(Browser.TakeChosen("batch-photos")) is { Count: > 0 } files) { Replace(Photos); Photos = files; } }
    public void TakeSignatures() { if (ChosenFile.From(Browser.TakeChosen("batch-signatures")) is { Count: > 0 } files) { Replace(Signatures); Signatures = files; } }

    private void Say(string status) { Status = status; window.Refresh(); }

    public async Task Run()
    {
        if (!Ready || List is null) return;
        Running = true;
        Results = Array.Empty<BatchRowResult>();
        Say("Reading the list…");
        try { await Make(List); }
        finally
        {
            Running = false;
            _pictures.Forget();
            window.Renderer.LetGo();
            window.Refresh();
        }
    }

    private async Task Make(ChosenFile list)
    {
        var csv = await Browser.FileText(list.Id);
        // shortcut: every photo of a batch is held in the page until its PDF is made; revisit if a list longer than this is ever wanted
        if (Batch.ReadRows(csv).Rows is { Count: > Pictures.MostBatchRows } rows)
        {
            Say($"This list has {rows.Count} rows, and a browser can make {Pictures.MostBatchRows} at a time. Split it into shorter lists, or use the desktop app.");
            return;
        }
        var session = window.Session;
        // duplicates across computers are only caught if the shared register has been read
        if (!await session.ReadSharedRegister()) Say("The shared register could not be reached, so numbers are checked against this computer only.");

        var geometry = session.Geometry;
        var byPath = Photos.Concat(Signatures).ToDictionary(f => f.Path);
        var outcome = await Batch.RunAsync(csv, Photos.Select(f => f.Path), Signatures.Select(f => f.Path),
            session.BatchServices(window.Measurer, _pictures.Decode, _pictures),
            async (photo, signature) =>
            {
                _pictures.Forget();
                if (photo is not null) await _pictures.Prepare(byPath[photo], person: true, Pictures.BatchTallest);
                if (signature is not null) await _pictures.Open(byPath[signature], Pictures.BatchTallest, "picture of the signature");
            },
            (i, n) => Say($"Checking {i} of {n}…"));

        Results = outcome.Results;
        if (outcome.Error.Length > 0) { Say(outcome.Error); return; }

        var good = outcome.Good;
        // SAFETY: Batch.PrepareRow gives every row that is Ok its Data and its Entry.
        var entries = good.Select(r => r.Data!).ToList();
        List<Func<PdfPage>> pages;
        if (Layout == Batch.LayoutCards) pages = window.Renderer.CardPages(geometry, entries, session.RotateBack);
        else
        {
            // SAFETY: Sheets.Plan falls back to the default paper for a name it does not know, and one card fits every paper in CardConfig.Papers.
            var plan = Sheets.Plan(Paper, Layout == Batch.LayoutPairs ? SheetMode.Pairs : SheetMode.Duplex)!;
            pages = window.Renderer.SheetPages(geometry, plan, entries, Sheets.Pages(entries.Count, plan, session.Flip), session.BackUpsideDown(plan));
        }
        Say($"Building the PDF: {pages.Count} page{Words.S(pages.Count)}…");
        await Window.LetItShow();
        var (name, title) = Batch.FileFor(good.Count, Layout != Batch.LayoutCards, DateTime.Now);
        var (error, pdf) = await Window.Made(name, async path =>
        {
            var problem = await PrintFiles.Write(path, pages, title, DateTime.Now);
            return (problem, problem.Length == 0);
        });
        if (error.Length > 0) { Say(error); return; }
        Browser.Download(name, "application/pdf", pdf);

        // only the rows that made it into the PDF are issued: here at once, and the shared register is told after (Session.IssueBatch)
        // SAFETY: as for Data above.
        var telling = session.IssueBatch(good.Select(r => r.Entry!).ToList());
        var skipped = outcome.Results.Count - good.Count;
        Say($"{good.Count} card{Words.S(good.Count)} saved as {name}" + (skipped > 0 ? $" · {skipped} row{Words.S(skipped)} skipped, see below." : ". Print at 100%."));
        if (await telling is { Length: > 0 } trouble) Say(Status + " " + trouble);
    }
}
