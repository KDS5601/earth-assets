using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

sealed class RecipeError(string code, string pointer, string message) : Exception(message)
{
    public string Code => code;
    public string Pointer => pointer;
}

record Part(double[] Center, double[] Size, double Yaw = 0);
record Recipe(string Id, string Kind, int Version, string Title, string Unit, string Source,
    string SourceUrl, string License, double? Lat = null, double? Lon = null, int Segments = 0,
    double? Km = null, string? Scope = null, Part[]? Parts = null, double[][]? Points = null, double? Width = null, string? Title_en = null)
{
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 32
    };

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
            "planet" => ["segments"],
            "terrain" => ["lat", "lon", "km"],
            "building" => ["lat", "lon", "scope", "parts"],
            "road" => ["lat", "lon", "width", "points"],
            _ => throw new RecipeError("invalid_kind", "/kind", "Choose planet, terrain, building or road.")
        };
        foreach (string key in shape)
            if (!doc.TryGetProperty(key, out _))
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
        model.Check();
        return model;
    }

    public void Check()
    {
        static bool Vec(double[]? a) => a is { Length: 3 } && a.All(x => double.IsFinite(x) && Math.Abs(x) <= 1000000);
        static void Require(bool condition, string path, string hint)
        {
            if (!condition) throw new RecipeError("invalid_recipe", path, hint);
        }
        Require(Id is not null && Regex.IsMatch(Id, @"\A[a-z0-9][a-z0-9-]{0,63}\z"), "/id", "Use 1–64 lowercase letters, digits or hyphens. Start with a letter or digit.");
        Require(Version >= 1, "/version", "Use a positive integer revision.");
        Require(Unit == "m", "/unit", "Convert lengths to metres and set unit to m.");
        Require(!string.IsNullOrWhiteSpace(Title), "/title", "Give the model a title.");
        Require(!string.IsNullOrWhiteSpace(Source), "/source", "Describe the source of the measurements.");
        Require(!string.IsNullOrWhiteSpace(License), "/license", "Describe reuse rights.");
        Require(SourceUrl is not null && SourceUrl.StartsWith("https://", StringComparison.Ordinal)
            && Uri.TryCreate(SourceUrl, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            uri.UserInfo.Length == 0 && !SourceUrl.Any(char.IsWhiteSpace), "/sourceUrl", "Use a public HTTPS reference without credentials.");
        if (Kind != "planet")
        {
            Require(Lat is >= -90 and <= 90, "/lat", "Latitude must be between -90 and 90 degrees.");
            Require(Lon is >= -180 and <= 180, "/lon", "Longitude must be between -180 and 180 degrees.");
        }
        switch (Kind)
        {
            case "planet":
                Require(Segments is 360 or 1080 or 2160, "/segments", "Use 360, 1080 or 2160 segments.");
                break;
            case "terrain":
                Require(Km is > 0 and <= 1000, "/km", "Square side length must be in (0, 1000] kilometres.");
                break;
            case "building":
                Require(Scope is "exterior" or "shared", "/scope", "Only exteriors or approved shared areas are in scope.");
                Require(Parts is { Length: > 0 and <= 2048 }, "/parts", "Provide 1–2048 box parts.");
                for (int i = 0; i < Parts!.Length; i++)
                {
                    var part = Parts[i];
                    Require(Vec(part?.Center), $"/parts/{i}/center", "Expected three finite [east, north, up] values in metres.");
                    Require(Vec(part!.Size) && part.Size.All(v => v > 0), $"/parts/{i}/size", "Use three positive dimensions in metres, each at most 1000000.");
                    Require(double.IsFinite(part.Yaw), $"/parts/{i}/yaw", "Expected a finite angle in degrees.");
                }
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
