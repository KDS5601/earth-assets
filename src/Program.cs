using System.Text.Json;
using System.Text.Json.Serialization;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
};
string catalog = File.ReadAllText("catalog.json");
var directory = JsonDocument.Parse(catalog).RootElement.GetProperty("items");
var files = new Dictionary<string, string>(StringComparer.Ordinal);
var models = new Dictionary<string, Recipe>(StringComparer.Ordinal);
Recipe Parse(string text)
{
    var result = JsonSerializer.Deserialize<Recipe>(text, json) ?? throw new InvalidDataException();
    result.Check(); return result;
}
foreach (var entry in directory.EnumerateArray())
{
    string id = entry.GetProperty("id").GetString()!;
    if (!System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,63}\z") ||
       entry.GetProperty("path").GetString() != $"models/{id}.json")
        throw new InvalidDataException("Bad catalog entry");
    var text = File.ReadAllText($"models/{id}.json");
    var model = Parse(text);
    if (model.Id != id || model.Kind != entry.GetProperty("kind").GetString() || model.Version != entry.GetProperty("version").GetInt32())
        throw new InvalidDataException("Mismatched recipe");
    files.Add(id, text);
    models.Add(id, model);
}
void Build(Recipe model)
{
    var mesh = Mesh.Create(model);
    var data = mesh.Glb(model);
    var dir = Path.Combine("out", "glb", $"v{model.Version}");
    Directory.CreateDirectory(dir);
    var target = Path.Combine(dir, model.Id + ".glb");
    File.WriteAllBytes(target, data);
    Console.WriteLine($"{target}   {mesh.Vertices} points, {mesh.Faces} triangles, {data.Length} bytes");
}

switch (args.FirstOrDefault() ?? "list")
{
    case "list": Console.Write(catalog); break;
    case "get" when args.Length == 2: Console.Write(files[args[1]]); break;
    case "build":
        if (args.Length == 2) Build(models[args[1]]);
        else if (args.Length == 1) foreach (var model in models.Values) Build(model);
        else throw new ArgumentException("build [id]");
        break;
    case "region" when args.Length == 4:
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var lat = double.Parse(args[1], culture);
        var lon = double.Parse(args[2], culture);
        var size = double.Parse(args[3], culture);
        var patch = models["seoul-terrain"] with { Id = "custom-region", Title = "Local terrain", Title_en = "Local terrain", Lat = lat, Lon = lon, Km = size };
        Build(patch); break;
    case "validate" when args.Length == 2:
        var draft = Parse(File.ReadAllText(args[1]));
        var preview = Mesh.Create(draft);
        Console.WriteLine($"{draft.Id}: {preview.Glb(draft).Length} bytes (not published)");
        break;
    case "test":
        void Check(bool condition, string reason) { if (!condition) throw new Exception(reason); }
        foreach (var r in models.Values)
        {
            var m = Mesh.Create(r);
            var glb = m.Glb(r);
            Check(BitConverter.ToInt32(glb) == 0x46546c67 && BitConverter.ToInt32(glb, 8) == glb.Length, r.Id);
            if (r.Kind == "planet")
            {
                Check(m.Faces == 2 * m.Vertices - 4, "triangle count");
                Check(Math.Abs(m.Positions[0].Y - 6356752) < 12000 && m.Min.X < -6300000 && m.Max.Z > 6300000, "earth axes");
            }
            if (r.Kind == "terrain")
            {
                Check(Math.Abs(m.Max.X - m.Min.X - r.Km!.Value * 1000) < .1, "width");
                Check(Math.Abs(m.Max.Z - m.Min.Z - r.Km.Value * 1000) < .1, "depth");
                if (r.Id == "halla-terrain") Check(m.Max.Y > 1400 && m.Min.Y < 0, "Halla and seafloor");
            }
            Console.WriteLine("OK " + r.Id);
        }
        var box = Parse(File.ReadAllText("examples/building.json"));
        var road = Parse(File.ReadAllText("examples/road.json"));
        Check(Mesh.Create(box).Faces == 12, "box"); Check(Mesh.Create(road).Faces == 4, "road");
        try { (box with { Scope = "private" }).Check(); throw new Exception("private scope"); } catch (InvalidDataException) { }
        try { (road with { Width = -2 }).Check(); throw new Exception("negative width"); } catch (InvalidDataException) { }
        Console.WriteLine("OK contribution formats and validation"); break;
    case "serve":
        var host = WebApplication.CreateBuilder(Array.Empty<string>());
        host.WebHost.UseUrls("http://127.0.0.1:5192");
        var app = host.Build();
        app.MapGet("/catalog.json", () => Results.Text(catalog, "application/json"));
        app.MapGet("/models/{id}.json", (string id) => files.TryGetValue(id, out var body) ? Results.Text(body, "application/json") : Results.NotFound());
        app.MapGet("/model.schema.json", () => Results.Text(File.ReadAllText("model.schema.json"), "application/json"));
        app.MapGet("/openapi.json", () => Results.Text(File.ReadAllText("openapi.json"), "application/json"));
        app.Run(); break;
    default:
        Console.Error.WriteLine("Earth list | get ID | build [ID] | region LAT LON KM | validate FILE | test | serve");
        Environment.ExitCode = 2; break;
}
