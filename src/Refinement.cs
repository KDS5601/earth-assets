using System.Text.Json;
using System.Text.RegularExpressions;

// A view token is an opaque reference assigned by the author. Pixels, filenames,
// EXIF and directions of private cameras are deliberately absent from this contract.
static class Refinement
{
    public static bool IsKey(string? key) => key is not null && Regex.IsMatch(key, @"\A[a-z0-9][a-z0-9-]{0,63}\z");
    static void Require(bool pass, string path, string hint, string code = "invalid_recipe")
    {
        if (!pass) throw new RecipeError(code, path, hint);
    }

    public static void CheckEvidence(Part p, string path)
    {
        Require(p.Detail is >= 0 and <= 2, path + "/detail", "Use 0 for inferred, 1 for visible outline or 2 for detailed visible features.");
        if (p.Detail == 0 && p.Evidence is null) return;
        Require(p.Key != null, path + "/key", "Use a stable key for observed geometry.");
        Require(p.Detail > 0 && p.Evidence is { Length: > 0 and <= 128 }, path + "/evidence",
            "Observed parts require 1–128 distinct photo references. Omit evidence for inferred geometry.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < p.Evidence!.Length; i++)
        {
            var item = p.Evidence[i];
            var ptr = $"{path}/evidence/{i}";
            Require(item != null && Regex.IsMatch(item.View, @"\Av[1-9][0-9]{0,7}\z") && seen.Add(item.View),
                ptr + "/view", "Assign an anonymous, unique view such as v1.");
            Require(item!.ImageSize is null || (item.ImageSize.Length == 2 && item.ImageSize.All(n => n > 0 && n <= 1000000)),
                ptr + "/imageSize", "Use upright integer width and height in pixels.");
            var rect = item.Rect;
            Require(rect is { Length: 4 } && rect.All(d => d >= 0 && d <= 1) && rect[0] < rect[2] && rect[1] < rect[3],
                ptr + "/rect", "Use normalized left, top, right, bottom in the upright photo.");
        }
    }

    public static void Preserve(Part before, Part after, string path)
    {
        Require(after.Detail >= before.Detail, path + "/detail", "Cannot lower the detail of a recorded observation.", "detail_loss");
        if (before.Finish != null)
            Require(after.Finish != null, path + "/finish", "Retain the surface finish.", "detail_loss");
        if (before.Detail == 0) return;
        if (before.Ellipsoids != null)
            Require(after.Ellipsoids != null && after.Ellipsoids.Length >= before.Ellipsoids.Length,
                path + "/ellipsoids", "Keep observed curves.", "detail_loss");
        if (before.Surface != null)
            Require(after.Surface != null && after.Surface.Indices.Length >= before.Surface.Indices.Length,
                path + "/surface", "Keep previously observed geometry or submit a simplification for separate review.", "detail_loss");
        Require(before.Color == null || after.Color != null, path + "/color", "Keep the documented color.", "detail_loss");
        foreach (var old in before.Evidence!)
            Require(after.Evidence!.Any(x => x.View == old.View && x.Rect.SequenceEqual(old.Rect) &&
                    (old.ImageSize == null || x.ImageSize?.SequenceEqual(old.ImageSize) == true)),
                path + "/evidence", "Do not discard or relabel previous observations.", "evidence_conflict");
    }

    static Part Combine(Part before, Part after, string path)
    {
        var all = (before.Evidence ?? []).ToDictionary(x => x.View);
        int original = all.Count;
        foreach (var observation in after.Evidence!)
        {
            if (!all.TryAdd(observation.View, observation))
            {
                var previous = all[observation.View];
                Require(previous.Rect.SequenceEqual(observation.Rect) && (previous.ImageSize == null ||
                    observation.ImageSize == null || previous.ImageSize.SequenceEqual(observation.ImageSize)), path + "/evidence",
                    "The same photo token has conflicting regions or dimensions for this part.", "evidence_conflict");
                if (previous.ImageSize == null) all[observation.View] = observation;
            }
        }
        var merged = after with { Evidence = all.Values.ToArray(), Color = after.Color ?? before.Color, Finish = after.Finish ?? before.Finish };
        Preserve(before, merged, path);
        Require(all.Count > original || after.Detail > before.Detail, path + "/evidence",
            "Supply another view or increase detail for this observation.", "no_new_evidence");
        CheckEvidence(merged, path);
        return merged;
    }

    public static Recipe Apply(JsonElement request, JsonElement? separateModel = null)
    {
        Require(request.ValueKind == JsonValueKind.Object, "", "Send a refinement request.");
        foreach (var field in request.EnumerateObject())
            Require(field.Name is "model" or "modelId" or "baseVersion" or "updates" or "additions",
                "/" + field.Name.Replace("~","~0").Replace("/","~1"), "Unexpected refinement field.", "unexpected_field");
        Require(!separateModel.HasValue || !request.TryGetProperty("model", out _), "/model", "Supply the model exactly once.");
        if (!separateModel.HasValue) Require(request.TryGetProperty("model", out _), "/model", "Missing model.", "required");
        foreach (var key in new[] { "modelId", "baseVersion" })
            Require(request.TryGetProperty(key, out _), "/" + key, "Missing refinement field.", "required");
        Recipe model;
        try { model = Recipe.Parse(separateModel ?? request.GetProperty("model")); }
        catch (RecipeError e) { throw new RecipeError(e.Code, "/model" + e.Pointer, e.Message); }
        Require(model.Kind == "building", "/model/kind", "Only exterior and shared building parts can be refined.");
        var id = request.GetProperty("modelId");
        var revision = request.GetProperty("baseVersion");
        Require(id.ValueKind == JsonValueKind.String && id.GetString() == model.Id, "/modelId", "Target ID differs from the supplied model.", "revision_conflict");
        Require(revision.ValueKind == JsonValueKind.Number && revision.TryGetInt32(out int v) && v == model.Version && v < int.MaxValue,
            "/baseVersion", "Check the supplied model revision and retry against the latest copy.", "revision_conflict");
        var parts = model.Parts!.ToList();
        var keys = new Dictionary<string,int>();
        for (int i = 0; i < parts.Count; i++)
            if (parts[i].Key is string k) keys.Add(k, i);
        var touched = new HashSet<string>();
        foreach (string field in new[] { "updates", "additions" })
        {
            if (!request.TryGetProperty(field, out var changes)) continue;
            Require(changes.ValueKind == JsonValueKind.Array && changes.GetArrayLength() is >= 1 and <= 8192, "/" + field, "Supply a non-empty list of parts.");
            int n = 0;
            foreach (var item in changes.EnumerateArray())
            {
                var path = $"/{field}/{n++}";
                Require(item.ValueKind == JsonValueKind.Object, path, "Expected a replacement part.");
                Recipe.CheckPartFields(item, path);
                Part part;
                try { part = item.Deserialize<Part>(Recipe.Options)!; }
                catch (JsonException) { throw new RecipeError("invalid_recipe", path, "Check part types and permitted fields."); }
                try { (model with { Parts = [part] }).Check(); }
                catch (RecipeError e) { throw new RecipeError(e.Code, path + e.Pointer["/parts/0".Length..], e.Message); }
                Require(part.Key != null && touched.Add(part.Key), path + "/key", "Supply one change per stable part key.");
                Require(part.Detail > 0, path + "/detail", "Photo refinement requires visible evidence.", "detail_loss");
                bool found = keys.TryGetValue(part.Key!, out int index);
                if (field == "updates")
                {
                    Require(found, path + "/key", "Unknown part. Use additions for new keys.", "unknown_part");
                    parts[index] = Combine(parts[index], part, path);
                }
                else
                {
                    Require(!found, path + "/key", "That part already exists. Use updates.", "duplicate_part");
                    parts.Add(part);
                }
            }
        }
        Require(touched.Count > 0, "", "Send updates or additions.");
        var next = model with { Version = model.Version + 1, Parts = parts.ToArray() };
        next.Check();
        return next;
    }
}
