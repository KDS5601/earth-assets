using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

sealed class RecipeError(string code, string pointer, string message) : Exception(message)
{
    public string Code => code;
    public string Pointer => pointer;
}

record Observation(string View, double[] Rect, int[]? ImageSize = null, double[][]? Outline = null);
record Surface(double[] Vertices, int[] Indices);
record Part(double[] Center, double[]? Size = null, double Yaw = 0, string? Key = null,
    int Detail = 0, Observation[]? Evidence = null, string? Color = null, Surface? Surface = null,
    double[][]? Ellipsoids = null, string? Finish = null);
record Recipe(string Id, string Kind, int Version, string Title, string Unit, string Source,
    string SourceUrl, string License, double? Lat = null, double? Lon = null, int Segments = 0,
    double? Km = null, string? Scope = null, Part[]? Parts = null, double[][]? Points = null, double? Width = null, string? Title_en = null, int[]? Tile = null,
    Capture[]? Captures = null, ArchivedPart[]? History = null,
    string? Grid = null, GroundControl[]? Corrections = null)
{
    [JsonIgnore] internal string? GroundAt { get; init; }

    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        MaxDepth = 32
    };

    public static void NoNulls(JsonElement doc, string pointer)
    {
        foreach (var p in doc.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Null)
                throw new RecipeError("invalid_recipe", pointer + "/" + p.Name, "Omit optional fields instead of sending null.");
    }

    internal static void CheckPartFields(JsonElement part, string pointer)
    {
        NoNulls(part, pointer);
        if (!part.TryGetProperty("evidence", out var observations) || observations.ValueKind != JsonValueKind.Array) return;
        int i = 0;
        foreach (var view in observations.EnumerateArray())
        {
            if (view.ValueKind == JsonValueKind.Object) NoNulls(view, $"{pointer}/evidence/{i}");
            i++;
        }
    }

    internal static void CheckCaptureFields(JsonElement item,string path)
    {
        NoNulls(item,path);
        if(item.TryGetProperty("video",out var frame) && frame.ValueKind==JsonValueKind.Object) NoNulls(frame,path+"/video");
    }

    internal Func<Part,int> SourceCounter()
    {
        var byId=(Captures??[]).ToDictionary(c=>c.View);
        return part=>(part.Evidence??[]).Select(o=>Video.Source(o,byId)).Distinct().Count();
    }

    // Input and problem paths use the same casing in the CLI, the API and Git.
    public static Recipe Parse(JsonElement doc)
    {
        if (doc.ValueKind != JsonValueKind.Object)
            throw new RecipeError("invalid_recipe", "", "Send a single JSON model object.");
        foreach (string key in new[] { "id", "version", "kind", "title", "unit", "source", "sourceUrl", "license" })
            if (!doc.TryGetProperty(key, out _))
                throw new RecipeError("required", "/" + key, "Missing required field.");
        if (!doc.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String)
            throw new RecipeError("invalid_kind", "/kind", "Expected a model kind.");
        string[] shape = kind.GetString() switch
        {
            "planet" => ["segments", "tile"],
            "terrain" => ["lat", "lon", "km", "grid", "captures", "corrections"],
            "building" => ["lat", "lon", "scope", "parts", "captures", "history"],
            "road" => ["lat", "lon", "width", "points"],
            _ => throw new RecipeError("invalid_kind", "/kind", "Choose planet, terrain, building or road.")
        };
        foreach (string key in shape)
            if (key is not ("segments" or "tile" or "captures" or "history" or "corrections" or "grid") && !doc.TryGetProperty(key, out _))
                throw new RecipeError("required", "/" + key, "Missing field for this kind.");
        foreach (var p in doc.EnumerateObject())
        {
            string pointer = "/" + p.Name.Replace("~", "~0").Replace("/", "~1");
            if (p.Name is not ("id" or "version" or "kind" or "title" or "title_en" or "unit" or "source" or "sourceUrl" or "license") &&
                !shape.Contains(p.Name))
                throw new RecipeError("unexpected_field", pointer, "This field is not part of the selected model kind.");
            if (p.Value.ValueKind == JsonValueKind.Null)
                throw new RecipeError("invalid_recipe", pointer, "Omit optional fields instead of sending null.");
        }
        if (kind.GetString() == "building" && doc.GetProperty("parts") is { ValueKind: JsonValueKind.Array } parts)
        {
            int i = 0;
            foreach (var p in parts.EnumerateArray())
            {
                if (p.ValueKind == JsonValueKind.Object) CheckPartFields(p, $"/parts/{i}");
                i++;
            }
        }
        foreach(var key in new[]{"captures","history","corrections"})
        {
            if (!doc.TryGetProperty(key,out var collection) || collection.ValueKind!=JsonValueKind.Array) continue;
            int index=0;
            foreach(var item in collection.EnumerateArray())
            {
                if(item.ValueKind==JsonValueKind.Object)
                {
                    if(key=="captures") CheckCaptureFields(item,$"/{key}/{index}");
                    else NoNulls(item,$"/{key}/{index}");
                    if(key=="corrections") Ground.CheckFields(item,$"/corrections/{index}");
                    if(key=="history" && item.TryGetProperty("part",out var inner) && inner.ValueKind==JsonValueKind.Object)
                        CheckPartFields(inner,$"/history/{index}/part");
                }
                index++;
            }
        }
        Recipe model;
        try
        {
            model = doc.Deserialize<Recipe>(Options) ?? throw new RecipeError("invalid_recipe", "", "Missing model.");
        }
        catch (JsonException e)
        {
            string pointer = Regex.Replace(e.Path ?? "$", @"\[(\d+)\]", "/$1").TrimStart('$').Replace('.', '/');
            throw new RecipeError("invalid_recipe", pointer, "Check the field names, required fields and JSON value types.");
        }
        if (model.Kind == "planet")
        {
            if (model.Tile != null && doc.TryGetProperty("segments", out _))
                throw new RecipeError("invalid_recipe", "/segments", "Supply tile or segments, not both.");
            if (model.Tile == null && !doc.TryGetProperty("segments", out _)) model = model with { Segments = 2160 };
        }
        model.Check();
        return model;
    }

    // Metadata is for short, human-readable attribution only. Model coordinates,
    // materials and observation tokens have separate typed fields.
    static void CheckText(string? text, string field, int limit)
    {
        if (text == null) return;
        if (text.Length > limit) throw new RecipeError("invalid_recipe", field, "Keep metadata within the field length limit.");
        var compact = string.Concat(Uri.UnescapeDataString(text).Where(c => !char.IsWhiteSpace(c)));
        if (compact.Contains("data:image/", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("data:video/", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains(";base64,", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("iVBORw0KGgo", StringComparison.Ordinal) ||
            compact.Contains("/9j/", StringComparison.Ordinal) ||
            compact.Contains("R0lGOD", StringComparison.Ordinal) ||
            compact.Contains("89504E470D0A1A0A", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(compact, @"UklGR[A-Za-z0-9+/]{5}XRUJQ") ||
            Regex.IsMatch(text, @"[A-Za-z0-9+/_-]{256}"))
            throw new RecipeError("invalid_recipe", field, "Do not include photos, video or encoded binary data in model metadata.");
    }

    internal static void CheckUrl(string? value, string path)
    {
        CheckText(value,path,2048);
        if(value==null || !value.StartsWith("https://",StringComparison.Ordinal) ||
            !Uri.TryCreate(value,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
            uri.UserInfo.Length!=0 || value.Any(char.IsWhiteSpace))
            throw new RecipeError("invalid_recipe",path,"Use a public HTTPS reference without credentials.");
    }

    public void Check()
    {
        static bool Vec(double[]? a) => a is { Length: 3 } && a.All(x => double.IsFinite(x) && Math.Abs(x) <= 1000000);
        static void Require(bool condition, string path, string hint)
        {
            if (!condition) throw new RecipeError("invalid_recipe", path, hint);
        }
        CheckText(Title, "/title", 512);
        CheckText(Title_en, "/title_en", 512);
        CheckText(Source, "/source", 4096);
        CheckText(License, "/license", 2048);
        Require(Id is not null && Regex.IsMatch(Id, @"\A[a-z0-9][a-z0-9-]{0,63}\z"), "/id", "Use 1–64 lowercase letters, digits or hyphens. Start with a letter or digit.");
        Require(Version >= 1, "/version", "Use a positive integer revision.");
        Require(Unit == "m", "/unit", "Convert lengths to metres and set unit to m.");
        Require(!string.IsNullOrWhiteSpace(Title), "/title", "Give the model a title.");
        Require(!string.IsNullOrWhiteSpace(Source), "/source", "Describe the source of the measurements.");
        Require(!string.IsNullOrWhiteSpace(License), "/license", "Describe reuse rights.");
        CheckUrl(SourceUrl,"/sourceUrl");
        if (Kind != "planet")
        {
            Require(Lat is >= -90 and <= 90, "/lat", "Latitude must be between -90 and 90 degrees.");
            Require(Lon is >= -180 and <= 180, "/lon", "Longitude must be between -180 and 180 degrees.");
        }
        switch (Kind)
        {
            case "planet":
                if (Tile != null) Require(Tile is [>= 0 and < 24, >= 0 and < 12] && Segments == 0, "/tile", "Use an integer [column, row] in the 24 by 12 world grid.");
                else Require(Segments is 360 or 1080 or 2160, "/segments", "Use 360, 1080 or 2160 segments.");
                break;
            case "terrain":
                Require(Km is > 0 and <= 1000, "/km", "Square side length must be in (0, 1000] kilometres.");
                Ground.Check(this);
                break;
            case "building":
                Require(Scope is "exterior" or "shared", "/scope", "Only exteriors or approved shared areas are in scope.");
                Require(Parts is { Length: > 0 and <= 8192 }, "/parts", "Provide 1–8192 parts.");
                var keys = new HashSet<string>(StringComparer.Ordinal);
                var views = new Dictionary<string, int[]>();
                long vertexCount = 0, indexCount = 0;
                for (int i = 0; i < Parts!.Length; i++)
                {
                    var part = Parts[i];
                    Require(Vec(part?.Center), $"/parts/{i}/center", "Expected three finite [east, north, up] values in metres.");
                    string path = $"/parts/{i}";
                    Require(double.IsFinite(part!.Yaw), path + "/yaw", "Expected a finite angle in degrees.");
                    if (part.Key is not null)
                        Require(Refinement.IsKey(part.Key) && keys.Add(part.Key), path + "/key", "Use a unique, stable part key.");
                    if (part.Color is not null)
                        Require(Regex.IsMatch(part.Color, @"\A#[a-fA-F0-9]{6}\z"), path + "/color", "Use an sRGB #RRGGBB color.");
                    Refinement.CheckEvidence(part, path);
                    foreach (var view in part.Evidence ?? [])
                        if (view.ImageSize != null && !views.TryAdd(view.View, view.ImageSize))
                            Require(views[view.View].SequenceEqual(view.ImageSize), path + "/evidence", "A view must have one upright pixel size.");
                    Require(part.Finish is null or "brick" or "timber" or "stone", path + "/finish", "Choose brick, timber or stone.");
                    if (part.Ellipsoids is { } bodies)
                    {
                        Require(part.Size == null && part.Surface == null, path + "/ellipsoids", "Choose one geometry type per part.");
                        Require(part.Key != null, path + "/key", "A curved part needs a stable key.");
                        Require(part.Finish == null, path + "/finish", "Planar finishes apply to boxes and surfaces.");
                        Require(bodies.Length is > 0 and <= 8192, path + "/ellipsoids", "Supply 1–8192 ellipsoids.");
                        for (int j = 0; j < bodies.Length; j++)
                        {
                            var body = bodies[j];
                            string where = $"{path}/ellipsoids/{j}";
                            Require(body is { Length: 6 } && body.All(x => double.IsFinite(x) && Math.Abs(x) <= 1000000)
                                && body.Skip(3).All(x => x is > 0 and <= 16), where, "Use offsets and three positive radii up to 16 m.");
                            long n = Mesh.Sections(body);
                            long rings = n / 2 - 1;
                            vertexCount += 2 + n * rings;
                            indexCount += 6 * n * rings;
                        }
                    }
                    else if (part.Surface is { } s)
                    {
                        Require(part.Size is null, path + "/size", "Choose either a surface or box dimensions.");
                        Require(part.Key is not null, path + "/key", "A mesh needs a stable part key.");
                        vertexCount += s.Vertices.Length / 3;
                        indexCount += s.Indices.Length;

                        Require(s.Vertices.Length >= 9 && s.Vertices.Length % 3 == 0 &&
                            s.Vertices.All(v => double.IsFinite(v) && Math.Abs(v) <= 1000000), path + "/surface/vertices",
                            "Supply flat triples of finite local offsets in metres.");
                        Require(s.Indices.Length >= 3 && s.Indices.Length % 3 == 0 &&
                            s.Indices.All(v => v >= 0 && v < s.Vertices.Length / 3), path + "/surface/indices",
                            "Supply complete triangles with zero-based indices into this surface.");
                    }
                    else
                    {
                        Require(Vec(part.Size) && part.Size!.All(v => v > 0), path + "/size", "Use three positive dimensions in metres, each at most 1000000.");
                        vertexCount += 24;
                        indexCount += 36;
                    }
                    Require(vertexCount <= 4000000 && indexCount <= 12000000, path, "Split the model above four million vertices or triangles, including generated geometry.");
                }
                if (Captures != null || History != null) Timeline.Check(this);
                break;
            case "road":
                Require(Width is > 0 and <= 500, "/width", "Road width must be in (0, 500] metres.");
                Require(Points is { Length: >= 2 and <= 16384 }, "/points", "Provide 2–16384 centreline points.");
                for (int i = 0; i < Points!.Length; i++)
                    Require(Vec(Points[i]), $"/points/{i}", "Expected three finite [east, north, up] values in metres.");
                break;
            default: throw new RecipeError("invalid_kind", "/kind", "Unknown model kind.");
        }
    }
}
