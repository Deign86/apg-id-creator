// What an issued ID said before each correction.
//
// Every correction adds one entry to the document's "edits": who made it,
// when, and each field it changed with its old and its new words. Entries
// are only ever added: the rules in apg-keystone refuse a correction that
// drops or rewords an earlier one. They go with the card to a new number,
// and are deleted with it when it is removed.
//
// A card this computer holds alone, or has not sent yet, keeps none.

using System.Globalization;
using System.Text.Json.Nodes;

namespace IdMaker.Core;

/// <summary>One field a correction changed. Field is the register's name for it (RegisterFields).</summary>
public sealed record IssuedChange(string Field, string Was, string Now);

/// <summary>One correction of an issued ID.</summary>
/// <param name="By">The email of the account that made it, or "" when it was not kept.</param>
/// <param name="Changes">Empty for one made before the old words were kept (v2.2.0).</param>
public sealed record IssuedEdit(string At, string By, IReadOnlyList<IssuedChange> Changes);

public sealed partial class Register
{
    /// <summary>The fields a correction can change, in the order they are told.</summary>
    private static readonly string[] Correctable = { "id", "name", "last", "first", "middle", "suffix", "title", "role1", "role2", "kind" };

    // the corrections of the shared register's cards, by number, as last read or made here
    private readonly Dictionary<string, IReadOnlyList<IssuedEdit>> _edits = new(StringComparer.Ordinal);

    /// <summary>What was corrected on this issued ID, newest first, as far as the shared register has been read.</summary>
    public IReadOnlyList<IssuedEdit> EditsOf(string id)
    {
        lock (_gate) return _edits.TryGetValue(id, out var edits) ? edits : Array.Empty<IssuedEdit>();
    }

    private void NoteEdits(string id, JsonObject? fields)
    {
        lock (_gate)
        {
            if (ParseEdits(fields) is { Count: > 0 } edits) _edits[id] = edits;
            else _edits.Remove(id);
        }
    }

    private static JsonArray EditValues(JsonObject? fields) =>
        fields?[RegisterFields.Edits]?["arrayValue"]?["values"] as JsonArray ?? new JsonArray();

    private static IReadOnlyList<IssuedEdit> ParseEdits(JsonObject? fields)
    {
        var edits = new List<IssuedEdit>();
        foreach (var one in EditValues(fields))
        {
            var edit = one?["mapValue"]?["fields"];
            var was = edit?["was"]?["mapValue"]?["fields"];
            var now = edit?["now"]?["mapValue"]?["fields"];
            edits.Add(new IssuedEdit(Value(edit?["at"]), Value(edit?["byEmail"]),
                Correctable.Select(f => new IssuedChange(f, Value(was?[f]), Value(now?[f]))).Where(c => c.Was != c.Now).ToList()));
        }
        // a correction made by v2.2.0 says who and when, and not what it said before
        var last = Value(fields?[RegisterFields.EditedAt]);
        if (last.Length > 0 && edits.All(e => string.CompareOrdinal(e.At, last) < 0)) edits.Add(new IssuedEdit(last, "", Array.Empty<IssuedChange>()));
        edits.Reverse();
        return edits;
    }

    /// <summary>Add to `after` what this correction changes, below every correction it already carries.</summary>
    private static void AddEdit(JsonObject before, JsonObject after, SavedSignIn who, string stamp)
    {
        var (was, now) = (new JsonObject(), new JsonObject());
        foreach (var field in Correctable)
        {
            var (old, made) = (Value(before[field]), Value(after[field]));
            if (old == made) continue;
            was[field] = Str(old);
            now[field] = Str(made);
        }
        var values = new JsonArray();
        foreach (var earlier in EditValues(before)) values.Add(earlier?.DeepClone());
        values.Add(MapOf(new JsonObject
        {
            ["at"] = Str(stamp), [RegisterFields.By] = Str(who.Uid), [RegisterFields.ByEmail] = Str(who.Email),
            ["was"] = MapOf(was), ["now"] = MapOf(now),
        }));
        after[RegisterFields.Edits] = new JsonObject { ["arrayValue"] = new JsonObject { ["values"] = values } };
    }

    private static JsonObject MapOf(JsonObject fields) => new() { ["mapValue"] = new JsonObject { ["fields"] = fields } };
}

public sealed partial record Screen
{
    private static string FieldTitle(string field) => field switch
    {
        "id" => "Number",
        "name" => "Name",
        "last" => "Last name",
        "first" => "First name",
        "middle" => "Middle name",
        "suffix" => "Suffix",
        "role2" => "Second role",
        "kind" => "This ID is for",
        _ => "Job title",
    };

    private static string Said(IssuedChange c, string words) =>
        words.Length == 0 ? "(blank)" : c.Field == "kind" ? (words == PersonKind.Intern ? "Intern" : words == PersonKind.Partner ? "Partner" : "Employee") : words;

    /// <summary>What was corrected on an issued ID, newest first: when, by whom, and each field from what to what. "" when nothing was.</summary>
    public static string EditsTold(IReadOnlyList<IssuedEdit> edits) => string.Join("\n\n", edits.Select(edit =>
    {
        var when = DateTimeOffset.TryParse(edit.At, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? at.ToLocalTime().ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture) : edit.At;
        var head = when + (edit.By.Length > 0 ? ", by " + edit.By : "");
        if (edit.Changes.Count == 0) return head + "\nWhat it said before was not kept.";
        // the whole name and title are made of their parts, so they are told only where a card had no parts
        bool Whole(string whole, params string[] parts) =>
            edit.Changes.Any(c => c.Field == whole) && !edit.Changes.Any(c => parts.Contains(c.Field) && c.Was.Length > 0);
        var (name, title) = (Whole("name", "last", "first", "middle", "suffix"), Whole("title", "role1", "role2"));
        var told = edit.Changes.Where(c => c.Field switch
        {
            "name" => name,
            "last" or "first" or "middle" or "suffix" => !name,
            "title" => title,
            "role1" or "role2" => !title,
            _ => true,
        }).ToList();
        return head + "\n" + string.Join("\n", told.Select(c => $"{FieldTitle(c.Field)}: {Said(c, c.Was)} → {Said(c, c.Now)}"));
    }));
}
