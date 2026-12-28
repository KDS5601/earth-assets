using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// Compare the staged catalog and model code against the trusted target revision.
// The input is data. This checker never follows sourceUrl or invokes a recipe.
static class ContributionCheck
{
    static readonly Regex Id = new(@"\A[a-z0-9][a-z0-9-]{0,63}\z");
    static readonly HashSet<string> ExternalAssets = new(StringComparer.OrdinalIgnoreCase) {
        ".blend", ".blend1", ".glb", ".gltf", ".obj", ".fbx", ".stl", ".ply", ".usdz",
        ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".dng", ".tif", ".tiff",
        ".mov", ".mp4", ".avi", ".webm", ".mkv", ".mpg", ".mpeg", ".m4v", ".3gp", ".mts", ".m2ts", ".ogv", ".wmv", ".avif", ".gif", ".zip", ".7z", ".exe", ".dll", ".pdb"
    };

    static string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git not found.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidDataException($"git {args[0]} failed. Fetch the target commit first.");
        return output;
    }

    static void Check(bool pass, string reason)
    {
        if (!pass) throw new InvalidDataException(reason);
    }

    static JsonObject Object(string input)
    {
        return JsonNode.Parse(input, documentOptions: Translation.DocumentOptions) as JsonObject
            ?? throw new InvalidDataException("Expected a JSON object.");
    }

    static Dictionary<string, JsonObject> Entries(string text)
    {
        var catalog = Object(text);
        Check(catalog["version"]?.GetValue<int>() == 1, "Unknown catalog version.");
        var result = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (catalog["items"] is not JsonArray items) throw new InvalidDataException("Catalog items must be an array.");
        foreach (var node in items)
        {
            var entry = node as JsonObject ?? throw new InvalidDataException("Expected a catalog entry.");
            var id = entry["id"]?.GetValue<string>() ?? "";
            Check(Id.IsMatch(id), "Invalid model ID.");
            Check(result.TryAdd(id, entry), $"Duplicate ID in catalog: {id}.");
        }
        return result;
    }

    static void CheckEntry(string id, JsonObject entry, JsonObject code)
    {
        var file = $"models/{id}.json";
        const string root = "https://raw.githubusercontent.com/KDS5601/earth-assets/main/";
        Check(entry["path"]?.GetValue<string>() == file && entry["recipe"]?.GetValue<string>() == root + file,
            $"{id}: catalog path or recipe URL differs from {file}.");
        foreach (var field in new[] { "id", "kind", "unit", "version", "title", "title_en", "lat", "lon", "km" })
        {
            Check(JsonNode.DeepEquals(entry[field], code[field]), $"{id}: catalog {field} differs from recipe.");
        }
        if (entry["parameters"] is JsonObject parameters)
        {
            foreach (var kv in parameters)
                Check(code.ContainsKey(kv.Key) && JsonNode.DeepEquals(kv.Value, code[kv.Key]),
                      $"{id}: parameters.{kv.Key} differs from recipe.");
            foreach (var key in new[] { "lat", "lon", "km", "segments" })
                Check(!code.ContainsKey(key) || parameters.ContainsKey(key), $"{id}: parameters.{key} is missing.");
        }
        else if (entry.ContainsKey("parameters") || code["kind"]?.GetValue<string>() is "planet" or "terrain")
            throw new InvalidDataException($"{id}: missing or invalid catalog parameters.");
    }

    static bool Changed(string id, JsonObject? previous, JsonObject code)
    {
        if (previous is null) return true;
        if (JsonNode.DeepEquals(previous, code)) return false;
        Check(JsonNode.DeepEquals(previous["kind"], code["kind"]), $"{id}: preserve the model kind for an existing ID.");
        Check(code["version"]!.GetValue<int>() > previous["version"]!.GetValue<int>(),
            $"{id}: increase version when changing an existing model.");
        return true;
    }

    static bool Nearby(Recipe a, Recipe b)
    {
        if (a.Id == b.Id || a.Kind != b.Kind || a.Lat is null || b.Lat is null) return false;
        const double rad = Math.PI / 180;
        var dy = (a.Lat.Value - b.Lat.Value) * rad;
        var dx = (a.Lon!.Value - b.Lon!.Value) * rad;
        var haversine = Math.Pow(Math.Sin(dy / 2), 2) + Math.Cos(a.Lat.Value * rad) *
            Math.Cos(b.Lat.Value * rad) * Math.Pow(Math.Sin(dx / 2), 2);
        // Screening only. Different objects may legitimately share an anchor.
        return haversine <= Math.Pow(Math.Sin(10.0 / (2 * 6371008.8)), 2);
    }

    static void CheckPath(string path)
    {
        Check(!ExternalAssets.Contains(Path.GetExtension(path)),
            "Move photographs, archives and generated binaries out of Git.");
        if (path.StartsWith("models/", StringComparison.Ordinal))
            Check(Regex.IsMatch(path, @"\Amodels/[a-z0-9][a-z0-9-]{0,63}\.json\z"),
                "Use models/<id>.json only. Remove extra files from models/.");
    }

    public static void Run(string target, string catalog, Dictionary<string, string> files, Dictionary<string, Recipe> models)
    {
        Check(Regex.IsMatch(target, @"\A[0-9a-f]{40}\z"), "Supply the full target commit SHA.");
        var before = Entries(Git("show", target + ":catalog.json"));
        var entries = Entries(catalog);
        var paths = Git("diff", "--no-renames", "--name-only", "--diff-filter=ACMRT", "-z", target, "HEAD", "--")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        foreach (var path in paths) CheckPath(path);
        var tracked = Git("ls-tree", "-r", "-z", "HEAD", "--", "models", "catalog.json")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        foreach (var row in tracked)
        {
            Check(row.StartsWith("100644 blob ", StringComparison.Ordinal), "Only regular JSON data files are allowed under models/ and catalog.json.");
            var path = row[(row.IndexOf('\t') + 1)..];
            if (path == "catalog.json") continue;
            CheckPath(path);
            var id = Path.GetFileNameWithoutExtension(path);
            Check(entries.ContainsKey(id), $"{id}: file is missing from catalog.json.");
        }
        Check(tracked.Length == entries.Count + 1, "The catalog and tracked model files must match exactly.");

        var notes = new List<string>();
        var compared = new HashSet<string>();
        var changedIds = new List<string>();
        foreach (var (id, entry) in entries)
        {
            var code = Object(files[id]);
            CheckEntry(id, entry, code);
            if (!paths.Contains($"models/{id}.json") && before.ContainsKey(id)) continue;
            var previous = before.ContainsKey(id) ? Object(Git("show", target + $":models/{id}.json")) : null;
            if (!Changed(id, previous, code)) continue;
            changedIds.Add(id);
            var model = models[id];
            if (model.Kind == "building")
                Fusion.CheckParts(model,previous);
            if(previous?["kind"]?.GetValue<string>()=="terrain" && previous["corrections"] is JsonArray priorControls)
            {
                var next=code["corrections"] as JsonArray;
                Check(next!=null && next.Count>=priorControls.Count && priorControls.Select((p,i)=>JsonNode.DeepEquals(p,next[i])).All(x=>x),
                      $"{id}: retain earlier terrain records, use replaces for a new observation.");
                foreach(var field in new[]{"lat","lon","km","grid"})
                    Check(JsonNode.DeepEquals(previous[field],code[field]),$"{id}: preserve the terrain reference frame.");
                if(previous["captures"] is JsonArray oldViews)
                    foreach(var oldView in oldViews)
                        Check(code["captures"] is JsonArray views && views.Any(v=>JsonNode.DeepEquals(oldView,v)),
                            $"{id}: retain prior terrain capture metadata.");
            }
            if (previous?["kind"]?.GetValue<string>() == "building")
            {
                using var doc = JsonDocument.Parse(previous.ToJsonString(), Translation.DocumentOptions);
                var prior = Recipe.Parse(doc.RootElement);
                CheckTimeline(prior,model);
                if(model.History?.Length> (prior.History?.Length ?? 0))
                    notes.Add($"  - Review dated changes and prior states for {id}.");
            }
            if(model.Kind=="terrain" && model.Corrections!=null)
                notes.Add($"  - Review {Ground.Active(model).Length} active terrain controls, datum, overlap and source uncertainty.");
            string old = previous is null ? "new" : $"v{previous["version"]}";
            notes.Add($"- {id} ({model.Kind}) {old} → v{model.Version}");
            if (previous is not null && (!JsonNode.DeepEquals(previous["lat"], code["lat"]) || !JsonNode.DeepEquals(previous["lon"], code["lon"])))
                notes.Add($"  - Review changed anchor for {id}.");
            compared.Add(id);
            foreach (var other in models.Values)
            {
                if (other.Kind != model.Kind || compared.Contains(other.Id)) continue;
                if (model.Kind=="road")
                    Fusion.CheckRoads(model,other,notes);
                else if(model.Kind=="terrain")
                    Fusion.CheckGround(model,other,notes);
                else if (Nearby(model,other))
                {
                    if(model.Kind=="building")Fusion.CheckBuildings(model,other,notes);
                    notes.Add($"  - Review possible duplicate: {id} and {other.Id} have anchors within about 10 m.");
                }
            }
        }
        foreach (var removed in before.Keys.Except(entries.Keys)) notes.Add($"- Removal: {removed}. Confirm intent and check published previews.");
        if (paths.Any(x => x.StartsWith("src/") || x.StartsWith(".github/") || x.StartsWith("grids/")))
            notes.Add("- Review implementation, workflow or elevation inputs separately from recipe data.");
        notes.Insert(0, $"Checked {entries.Count} registered models. {changedIds.Count} new or revised.");
        notes.Add("Passing checks do not verify source rights, real-world accuracy or privacy. Review the current PR head before merging.");
        var report = string.Join(Environment.NewLine, notes);
        Console.WriteLine(report);
        var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrWhiteSpace(summary)) File.AppendAllText(summary, report + Environment.NewLine);
    }

    static void CheckTimeline(Recipe prior, Recipe model)
    {
        static bool Same<T>(T a, T b) => JsonSerializer.SerializeToUtf8Bytes(a,Recipe.Options)
            .AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b,Recipe.Options));
        var views=(model.Captures??[]).ToDictionary(c=>c.View);
        foreach(var c in prior.Captures ?? [])
            Check(views.TryGetValue(c.View,out var copy) && Same(c,copy),$"{prior.Id}: capture metadata was changed or dropped.");
        var current = model.Parts!.Where(p => p.Key != null).ToDictionary(p => p.Key!);
        var old=prior.History??[];
        var history=model.History??[];
        Check(history.Length>=old.Length,$"{prior.Id}: historical states removed.");
        for(int i=0;i<old.Length;i++)
        {
            var item=history[i];
            Check(item.Until == old[i].Until && Same(old[i].Part with {Evidence=item.Part.Evidence},item.Part),
                $"{prior.Id}: archived geometry or boundary changed.");
            Refinement.Preserve(old[i].Part,item.Part,$"/history/{i}");
        }
        var added=history.Skip(old.Length).GroupBy(h=>h.Part.Key!).ToDictionary(g=>g.Key,g=>g.First());
        foreach (var part in prior.Parts!.Where(p => p.Detail > 0))
        {
            Check(current.TryGetValue(part.Key!, out var replacement), $"{prior.Id}: missing observed part {part.Key}.");
            if(added.TryGetValue(part.Key!,out var archived))
                Check(Same(part,archived.Part),$"{prior.Id}: keep the prior state exactly when recording a change.");
            else Refinement.Preserve(part, replacement!, $"/{prior.Id}/{part.Key}");
        }
    }

    public static void SelfTest()
    {
        static void MustReject(Action action)
        {
            try { action(); } catch (InvalidDataException) { return; }
            throw new Exception("Expected rejection.");
        }
        var example = Object(File.ReadAllText("examples/building.json"));
        var same = example.DeepClone().AsObject();
        Check(!Changed("example-building", example, same), "Unchanged recipe was rejected.");
        same["title"] = "Revision";
        MustReject(() => Changed("example-building", example, same));
        same["version"] = 2;
        Check(Changed("example-building", example, same), "Revision was rejected.");
        same["kind"] = "road";
        MustReject(() => Changed("example-building", example, same));
        MustReject(() => Entries("{\"version\":1,\"items\":[{\"id\":\"x\"},{\"id\":\"x\"}]}"));
        MustReject(() => CheckPath("models/photo.JPG"));
        MustReject(() => CheckPath("examples/video.WEBM"));
        MustReject(() => CheckPath("models/extra/house.json"));
        MustReject(() => CheckPath("out/building.glb"));
        var entry = Entries(File.ReadAllText("catalog.json"))["halla-terrain"];
        var code = Object(File.ReadAllText("models/halla-terrain.json"));
        CheckEntry("halla-terrain", entry, code);
        entry["lat"] = 0;
        MustReject(() => CheckEntry("halla-terrain", entry, code));
        var model = Recipe.Parse(JsonDocument.Parse(example.ToJsonString()).RootElement);
        var neighbor = model with { Id = "neighbor", Lon = -179.99999 };
        Check(Nearby(model with { Lon = 179.99999 }, neighbor), "Date-line duplicate was missed.");
        Check(!Nearby(model with { Lon = 179 }, neighbor), "Distant anchors were flagged.");
        FusionTests.Run();
        Console.WriteLine("OK contribution checks");
    }
}
