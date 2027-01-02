// What the page does when the operator does something. It decides nothing
// about the card or the steps itself: it passes on what was done to the
// Session and draws what Screen.From says (Window.razor). The same order of
// things as windows/IdMaker.App/MainWindow.xaml.cs.

using System.Globalization;
using IdMaker.Core;
using IdMaker.Web.Platform;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace IdMaker.Web;

public partial class Window : IDisposable
{
    private const string TitleCustomId = "role1-custom", Title2CustomId = "role2-custom";
    private const string AppearanceKey = "appearance", MatchDevice = "system";
    private const double SheetPpm = 2 * 96 / 25.4;       // twice a screen pixel, for a sharp picture
    private static double PreviewPpm => CardConfig.PrintPxPerMm;
    private const string PdfType = "application/pdf";

    /// <summary>The register of whoever signed in, and what this browser remembers: Gate.razor's.</summary>
    [Parameter, EditorRequired] public Register Register { get; set; } = null!;
    [Parameter, EditorRequired] public LocalStore Store { get; set; } = null!;
    /// <summary>Nobody is signed in any more: this page is to close.</summary>
    [Parameter, EditorRequired] public EventCallback Left { get; set; }

    private LocalStore _store = null!;
    private readonly Pictures _pictures = new();
    private readonly CanvasMeasurer _measurer = new();
    private Session _session = null!;                   // these five are made in OnInitialized, before anything is drawn
    private TemplateStore _templates = null!;
    private DesignDesk _design = null!;
    private CanvasRenderer _renderer = null!;
    private BatchRun _batch = null!;

    private bool _front = true;                         // which side the preview shows
    private bool _loaded;
    private string _loadError = "";
    private string? _tool;                              // which tool is open, if any
    private string _theme = MatchDevice;
    private bool _onNumber;                             // the cursor is on the year or the number
    private bool _preparing;                            // a photo is being opened
    private bool _readingScan;
    private string _sigError = "";
    private bool _signing;
    private bool _left;                                 // nobody is signed in any more, and Gate.razor has been told
    private bool _showPrompt;
    private string _copySays = "";
    private bool _saving, _saved;
    private int _savedCount;
    private string _savedName = "", _savedNote = "", _saveError = "", _picturesSaid = "";
    private byte[] _savedPdf = Array.Empty<byte>();     // for "Download it again"
    private (double X, double Y, double Dx, double Dy)? _drag;
    private (string Question, string Yes, TaskCompletionSource<bool> Answer)? _asking;
    private string? _focus;                             // where the cursor goes once what was just changed is drawn

    internal Session Session => _session;
    internal CanvasRenderer Renderer => _renderer;
    internal CanvasMeasurer Measurer => _measurer;
    internal bool Loaded => _loaded;
    internal void Refresh() => StateHasChanged();
    internal void FocusNext(string id) { _focus = id; StateHasChanged(); }

    protected override void OnInitialized()
    {
        _store = Store;
        _session = new Session(Register, new TitleList(_store), _store, post: action => InvokeAsync(action));
        _session.Changed += StateHasChanged;
        _templates = new TemplateStore(_store);
        _design = new DesignDesk(_session, _templates, "/art");
        _renderer = new CanvasRenderer(_measurer);
        _batch = new BatchRun(this);
        _theme = _store.Get(AppearanceKey) ?? MatchDevice;
    }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            // a design put in earlier is still the one in use; the record of it is no use without its pictures
            var own = _templates.Restore() && _templates.HasArtwork;
            if (!await Browser.Boot(own)) _templates.Clear();
            _design.Apply();
            // Only now: whether a name fits the card cannot be answered without the fonts.
            _session.Measurer = _measurer;
            _loaded = true;
            _focus = "last";
        }
        catch (System.Runtime.InteropServices.JavaScript.JSException e)
        {
            _loadError = $"The card could not be loaded: {e.Message} Open this page again.";
            return;
        }
        StateHasChanged();
        // One of the cards saved while the register was out of reach may have been refused: that cannot wait to be found.
        if (_session.HasSharedRegister && await _session.WarmRegister()) _tool = ToolKey.Register;
    }

    /// <summary>What only the page knows. Core decides the rest of the screen from it (Screen.From).</summary>
    private ScreenInput State() => new(HostPlatform.Web)
    {
        Front = _front, Loaded = _loaded, LoadError = _loadError,
        Saved = _saved, SavedCount = _savedCount, Saving = _saving,
        CheckingPhoto = _preparing || _session.CheckingPhoto,
        RemoverReady = _pictures.RemoverProblem.Length == 0, RemoverProblem = _pictures.RemoverProblem,
        SignatureError = _sigError, EditingMap = _editingMap, Tool = _tool,
    };

    /* ---- once drawn: the canvases, the cursor --------------------- */

    protected override void OnAfterRender(bool firstRender)
    {
        // signed out here, or the register stopped taking the sign-in
        if (!Register.SignedIn)
        {
            if (!_left) { _left = true; _ = InvokeAsync(Left.InvokeAsync); }
            return;
        }
        if (_asking is not null) Browser.Modal("ask");
        if (_loaded) DrawCanvases();
        Browser.Guard(!_saved && (_session.StartedCard || _session.Queue.Count > 0));
        if (_focus is { } id) { _focus = null; Browser.Focus(id); }
    }

    private void DrawCanvases()
    {
        var s = _session;
        if (s.StepIndex == Session.LastStep)
        {
            if (s.SheetPreview() is { } sheet)
                Browser.Show("sheet", _renderer.Sheet(s.Geometry, sheet.Plan, sheet.Entries, sheet.Page, sheet.BackUpsideDown, SheetPpm).ToJsonString());
            if (s.Ready()) Browser.Show("summary", _renderer.Front(s.Geometry, s.CardData(), PreviewPpm).ToJsonString());
            return;
        }
        Browser.Show("card", (_front ? _renderer.Front(s.Geometry, s.CardData(), PreviewPpm) : CanvasRenderer.Back(PreviewPpm, s.RotateBack)).ToJsonString());
        Browser.Follow("card-surface");
        if (s.StepIndex != (int)Step.Sign) return;
        if (s.Signature is ScannedSignature scan) Browser.Show("signature", _renderer.Proof(scan).ToJsonString());
        else Browser.ShowPad("signature", "No signature yet", Parts.PadInk.Units, SignatureInk.PadAspect, new Parts.PadInk(s.Signature as DrawnSignature).Drawn());
    }

    /// <summary>Where the step being filled in prints, outlined on the card, and what the outline says.</summary>
    private (string Style, string Label)? Landing(int step)
    {
        (BoxKey Box, string Label)? at = step switch
        {
            (int)Step.Name => (BoxKey.Name, "Name"),
            (int)Step.Title => _onNumber || Screen.LandingFor(_session, step) == FocusTarget.Seq ? (BoxKey.EmployeeNo, "Employee number") : (BoxKey.Title, "Job position"),
            (int)Step.Photo => (BoxKey.Photo, "Photo"),
            (int)Step.Sign => (BoxKey.Signature, "Signature"),
            _ => null,
        };
        if (at is not { } f) return null;
        // a signature made bigger than its box is outlined where it reaches
        return (OnCard(f.Box == BoxKey.Signature ? _session.SignatureArea() : _templates.Box(f.Box)), f.Label);
    }

    /// <summary>A place on the card, as a style: shares of the card, whatever size it is drawn.</summary>
    internal static string OnCard(RectMm b) =>
        $"left:{N(100 * b.X / CardConfig.CardWidthMm)}%;top:{N(100 * b.Y / CardConfig.CardHeightMm)}%;width:{N(100 * b.W / CardConfig.CardWidthMm)}%;height:{N(100 * b.H / CardConfig.CardHeightMm)}%";

    private static string N(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Says(bool yes) => yes ? "true" : "false";

    /* ---- moving between steps ------------------------------------- */

    // Core names where the cursor goes (Screen.AfterMove); this is which control that is here.
    private static string? ControlFor(FocusTarget target) => target switch
    {
        FocusTarget.Last => "last", FocusTarget.First => "first", FocusTarget.Middle => "middle", FocusTarget.Suffix => "suffix",
        FocusTarget.Kind => "kind",
        FocusTarget.TitleChoice => "role1-first", FocusTarget.TitlePicked => "role1-picked,role1-first", FocusTarget.TitleCustom => TitleCustomId,
        FocusTarget.Title2Choice => "role2-first", FocusTarget.Title2Custom => Title2CustomId,
        FocusTarget.Seq => "seq", FocusTarget.PhotoButton => "photo", FocusTarget.SignButton => "sign-now",
        FocusTarget.SaveButton => "save", FocusTarget.NewIdButton => "new-id",
        _ => null,
    };

    private void AfterMove(int from, MoveResult? result = null)
    {
        var after = Screen.AfterMove(_session, from, result, _saved, openSigningOnArrival: true);
        if (after.ShowFront) _front = true;
        _saved = after.Saved;
        if (after.StepChanged) { _saveError = _picturesSaid = _copySays = ""; _onNumber = false; }
        if (after.Focus is { } target) _focus = ControlFor(target);
        if (after.OpenSigning) _signing = true;
    }

    private void Go(Action move) { var from = _session.StepIndex; move(); AfterMove(from); }
    private void Move(Func<MoveResult> move) { var from = _session.StepIndex; AfterMove(from, move()); }
    private void Next() { if (_loaded && _session.StepIndex != Session.LastStep) Move(_session.NextStep); }

    /* ---- asking --------------------------------------------------- */

    internal Task<bool> Ask(string question, string yes)
    {
        var answer = new TaskCompletionSource<bool>();
        _asking = (question, yes, answer);
        StateHasChanged();
        return answer.Task;
    }

    private void Answer(bool yes)
    {
        var asked = _asking;
        _asking = null;
        asked?.Answer.SetResult(yes);
    }

    private const string DiscardAsks = "Discard the ID you have started? The cards already in this print are kept.";

    private async Task CancelAdd()
    {
        if (!_session.StartedCard || await Ask(DiscardAsks, "Discard")) Go(_session.CancelAdding);
    }

    private async Task SkipReprint(string asks)
    {
        if (asks.Length == 0 || await Ask(asks, "Leave out")) Go(_session.SkipReprint);
    }

    /// <summary>Put the card on screen aside and fill the form from the first issued ID to print again.</summary>
    internal async Task StartReprint(Func<bool> start)
    {
        if (_session.StartedCard && !_saved && !await Ask(DiscardAsks, "Discard")) return;
        var from = _session.StepIndex;
        if (start())
        {
            _saved = false;
            _tool = null;
            AfterMove(from);
        }
        StateHasChanged();
    }

    /// <summary>Sign out, and close the page with what is on it.</summary>
    internal async Task SignOut()
    {
        var unsaved = !_saved && (_session.StartedCard || _session.Queue.Count > 0);
        if (unsaved && !await Ask("Sign out? The IDs you have started and not saved are discarded.", "Sign out")) return;
        _session.SignOut();
        StateHasChanged();
    }

    public void Dispose()
    {
        _session.Changed -= StateHasChanged;
        Browser.Guard(false);
    }

    /* ---- light or dark -------------------------------------------- */

    private void Theme(string choice)
    {
        _theme = choice;
        // following the device is the default, and needs nothing kept
        _store.Set(AppearanceKey, choice == MatchDevice ? null : choice);
        Browser.SetTheme(choice);
    }

    /* ---- the photo ------------------------------------------------ */

    private Task PhotoChosen() => TakePhoto(ChosenFile.From(Browser.TakeChosen("photo-file")).FirstOrDefault());
    private Task PhotoDropped() => TakePhoto(ChosenFile.From(Browser.TakeDropped()).FirstOrDefault());

    private async Task TakePhoto(ChosenFile? file)
    {
        if (file is null || _preparing || _session.CheckingPhoto) return;
        _preparing = true;
        StateHasChanged();
        var card = _session.CardSerial;
        try
        {
            await _pictures.Prepare(file, person: true);
            // the card it was for was put aside meanwhile: it must not land on the one that replaced it
            if (card == _session.CardSerial && await _session.TakePhoto(file.Path, _pictures.Decode, _pictures)) _front = true;
        }
        finally
        {
            _preparing = false;
            _pictures.Forget();
            Browser.ForgetFile(file.Id);
        }
    }

    // dragging the photo on the card itself, and the wheel to resize it
    private void CardDown(PointerEventArgs e)
    {
        if (e.Button != 0 || !Screen.CanDragPhoto(_session, _front, _editingMap) || Last(Browser.TrailSoFar()) is not { } at) return;
        _drag = (at.X, at.Y, _session.Adjust.Dx, _session.Adjust.Dy);
    }

    private void CardMove(PointerEventArgs e)
    {
        if (_drag is { } d && Last(Browser.TrailSoFar()) is { } at) _session.SetAdjustOffset(d.Dx + at.X - d.X, d.Dy + at.Y - d.Y);
    }

    private void CardUp(PointerEventArgs e) { CardMove(e); _drag = null; }

    /// <summary>The last place the pointer was, in the card's millimetres.</summary>
    internal static (double X, double Y)? Last(double[] trail) =>
        trail.Length < 3 ? null : (trail[^3] * CardConfig.CardWidthMm, trail[^2] * CardConfig.CardHeightMm);

    /// <summary>A handler only while it is wanted: a pointer merely passing over the card redraws nothing.</summary>
    private EventCallback<PointerEventArgs> While(bool wanted, Action<PointerEventArgs> handler) =>
        wanted ? EventCallback.Factory.Create(this, handler) : default;

    private void CardWheel(WheelEventArgs e)
    {
        var up = e.DeltaY < 0;
        if (Screen.CanSizeSignature(_session, _front, _editingMap))
            _session.SetSignatureSize(_session.SignatureSizeShown + (up ? 1 : -1) * _session.Geometry.Signature.SizeStep);
        else if (Screen.CanDragPhoto(_session, _front, _editingMap))
            _session.SetZoom(_session.Adjust.Zoom * (up ? 1 + CardConfig.Photo.ZoomStep : 1 - CardConfig.Photo.ZoomStep));
    }

    private async Task CopyPrompt()
    {
        if (await Browser.Copy(CardConfig.PhotoPrompt)) { _copySays = "Copied."; return; }
        // the browser would not allow it: show and select it so it can still be copied by hand
        _showPrompt = true;
        _copySays = "Selected. Copy it from here.";
        StateHasChanged();
        await Task.Yield();
        Browser.SelectAll("prompt");
    }

    /* ---- the signature -------------------------------------------- */

    private void SignNow() => _signing = true;

    private void Signed(DrawnSignature? signature)
    {
        _signing = false;
        if (signature is null) { _focus = "sign-now"; return; }     // left: whatever was there stays
        _sigError = "";
        _session.SetSignature(signature);
        _front = true;
        _focus = "next";                                            // signed: the next thing to do is move on
    }

    private void ClearSignature()
    {
        _sigError = "";
        _session.SetSignature(null);
        _focus = "sign-now";
    }

    private async Task ScanChosen()
    {
        if (ChosenFile.From(Browser.TakeChosen("scan-file")).FirstOrDefault() is not { } file || _preparing) return;
        _preparing = _readingScan = true;
        StateHasChanged();
        var card = _session.CardSerial;
        try
        {
            await _pictures.Prepare(file, person: false, what: "picture of the signature");
            if (card != _session.CardSerial) return;
            var scan = await _session.TakeSignatureScan(file.Path, _pictures.Decode);
            if (!scan.Landed) return;
            // a scan that cannot be read leaves whatever signature was there
            _sigError = scan.Error;
            if (scan.Error.Length == 0) _front = true;
        }
        finally
        {
            _preparing = _readingScan = false;
            _pictures.Forget();
            Browser.ForgetFile(file.Id);
        }
    }

    /* ---- saving the print ----------------------------------------- */

    private void CopiesTyped(string? text) =>
        _session.SetCopies(int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null);

    /// <summary>
    /// Make the PDF, and only once it is whole mark its cards as issued
    /// (Session.SavePrint). It is made in this page's memory and then handed
    /// to the browser to download.
    /// </summary>
    private async Task SavePrint()
    {
        if (_saving || !_loaded || _session.Print() is not { } job) return;
        _saving = true;
        _saveError = _savedNote = "";
        StateHasChanged();
        await LetItShow();
        var name = _session.PrintFile().FileName;
        PrintSaved saved;
        try
        {
            (saved, _savedPdf) = await Made(name, async path =>
            {
                var s = await _session.SavePrint(path, job, _renderer.SheetPages(_session.Geometry, job.Plan, job.Entries, job.Pages, job.BackUpsideDown));
                return (s, s.Error.Length == 0);
            });
        }
        finally { _saving = false; }
        if (saved.Error.Length > 0) { _saveError = saved.Error; return; }

        _saved = true;
        _savedCount = saved.Cards;
        _savedName = name;
        DownloadPrint();
        FocusNext("new-id");
        // the shared register has been told meanwhile
        _savedNote = await saved.Trouble;
    }

    private void DownloadPrint() => Browser.Download(_savedName, PdfType, _savedPdf);

    /// <summary>A moment for the browser to draw what was just said, before work that holds the page still.</summary>
    internal static Task LetItShow() => Task.Delay(50);

    /// <summary>
    /// Core writes a PDF to a file. Here that file is in this page's memory:
    /// it is read back, and removed, once it is whole.
    /// </summary>
    internal static async Task<(T Result, byte[] Pdf)> Made<T>(string name, Func<string, Task<(T Result, bool Ok)>> write)
    {
        var folder = Directory.CreateTempSubdirectory("print");
        try
        {
            var path = Path.Combine(folder.FullName, name);
            var (result, ok) = await write(path);
            return (result, ok ? await File.ReadAllBytesAsync(path) : Array.Empty<byte>());
        }
        finally { folder.Delete(recursive: true); }
    }

    private async Task SavePictures()
    {
        if (!_loaded || !_session.Ready()) return;
        var front = Path.GetFileNameWithoutExtension(_session.PrintFile().FileName) + "-front.png";
        var back = PrintFiles.BackPictureFor(front, "");
        try
        {
            await Browser.DownloadPng(_renderer.Front(_session.Geometry, _session.CardData(), CardConfig.PrintPxPerMm).ToJsonString(), front);
            await Browser.DownloadPng(CanvasRenderer.Back(CardConfig.PrintPxPerMm, _session.RotateBack).ToJsonString(), back);
            // pictures are a proof to look at, not a print: the card is issued when the PDF is saved
            _picturesSaid = PrintFiles.PicturesSaved(front, back);
        }
        catch (System.Runtime.InteropServices.JavaScript.JSException e) { _saveError = $"The pictures couldn’t be made {Words.Why(e)}. Try again."; }
    }

    private void NewId()
    {
        _saved = false;
        _savedPdf = Array.Empty<byte>();
        Go(_session.NewId);
    }

    /* ---- the tools ------------------------------------------------ */

    private async Task Rail(string tool)
    {
        if (_editingMap) StopAdjusting();
        _tool = _tool == tool ? null : tool;
        if (_tool == ToolKey.Register) await _session.RefreshIssued();
    }

    private void CloseTool()
    {
        if (_editingMap) StopAdjusting();
        if (_tool is { } was) _focus = "rail-" + was;
        _tool = null;
    }

    /* ---- the card design ------------------------------------------ */

    private bool _editingMap;
    private Parts.MapBoxes? _map;
    private string _designSaid = "";
    private ChosenFile? _frontFile, _backFile;
    private (string Head, IReadOnlyList<string> Lines) _contrast = ("", Array.Empty<string>());

    private void MapMoved() => _design.Apply();

    private void StartAdjusting()
    {
        // not once a card is started; and Core keeps the map as it is now, for Discard to put back
        if (!_design.Begin()) return;
        _front = _editingMap = true;
        _tool = ToolKey.Design;
    }

    // Leaving the editor by any route keeps the changes (DesignDesk.End). Discard is right there for the other direction.
    private void StopAdjusting() { _editingMap = false; _design.End(); }

    private void FinishAdjusting(Func<string> finish)
    {
        _editingMap = false;
        _designSaid = finish();
        ShowContrastWarnings();                         // the boxes may have been moved somewhere lighter
        _focus = "map-show";
    }

    private void ShowContrastWarnings() => _contrast = Screen.ContrastReport(_templates.Warnings(new RgbaImage(
        TemplateStore.ArtworkWidth, TemplateStore.ArtworkHeight, Browser.ArtPixels(TemplateStore.ArtworkWidth, TemplateStore.ArtworkHeight))));

    private void ArtworkChosen(bool front)
    {
        if (ChosenFile.From(Browser.TakeChosen(front ? "front-file" : "back-file")).FirstOrDefault() is not { } file) return;
        if (front) _frontFile = file; else _backFile = file;
    }

    private async Task UseArtwork()
    {
        if (_frontFile is not { } front || _backFile is not { } back) return;
        try
        {
            var said = await Browser.OfferArt(front.Id, back.Id);
            if (said.StartsWith('!')) { _designSaid = DesignDesk.ArtworkNotUsable(new NotSupportedException(said[1..])); return; }
            var n = said.Split(',').Select(t => int.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            foreach (var (side, w, h) in new[] { ("front", n[0], n[1]), ("back", n[2], n[3]) })
                if (TemplateStore.ArtworkShapeProblem(side, w, h) is { Length: > 0 } problem) { _designSaid = problem; return; }
            // stored at the printing size, so everything downstream agrees
            await Browser.UseArt(TemplateStore.ArtworkWidth, TemplateStore.ArtworkHeight);
            _designSaid = _design.Adopt(front.Name, (n[0], n[1]), (n[2], n[3]));
            ShowContrastWarnings();
            StartAdjusting();                           // the map is wherever it was, which is unlikely to suit new artwork
        }
        catch (System.Runtime.InteropServices.JavaScript.JSException e) { _designSaid = DesignDesk.ArtworkNotUsable(e); }
    }

    private async Task BackToBuiltIn()
    {
        if (!await Ask("Go back to the card the app was built with? The artwork and the map you set up here are removed from this computer.", "Go back")) return;
        _editingMap = false;
        await Browser.BuiltInArt();
        _designSaid = _design.BackToBuiltIn();
        _frontFile = _backFile = null;
        ShowContrastWarnings();
    }
}
