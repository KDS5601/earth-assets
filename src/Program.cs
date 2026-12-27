using System.Text.Json;

string catalog = File.ReadAllText("catalog.json");
using var catalogDocument = JsonDocument.Parse(catalog, Translation.DocumentOptions);
var directory = catalogDocument.RootElement.GetProperty("items");
var files = new Dictionary<string, string>(StringComparer.Ordinal);
var models = new Dictionary<string, Recipe>(StringComparer.Ordinal);
Recipe Parse(string text)
{
    using var doc = JsonDocument.Parse(text, Translation.DocumentOptions);
    return Recipe.Parse(doc.RootElement);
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
    case "translate" when args.Length == 3:
        try
        {
            var draft = Parse(File.ReadAllText(args[1]));
            var mesh = Translation.Prepare(draft);
            if (args[0] == "translate")
            {
                var format = Path.GetExtension(args[2]).ToLowerInvariant();
                if (format is not (".glb" or ".obj")) throw new ArgumentException("Use a .glb or .obj output path.");
                await using var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write);
                await Translation.Write(mesh, draft, format[1..], output, CancellationToken.None);
            }
            Console.WriteLine(JsonSerializer.Serialize(Translation.Report(mesh, draft)));
        }
        catch (Exception ex) when (ex is JsonException or RecipeError or IOException or ArgumentException)
        {
            Console.Error.WriteLine(ex is RecipeError error ? $"{error.Code} {error.Pointer}: {error.Message}" : ex.Message);
            Environment.ExitCode = 1;
        }
        break;
    case "check-pr" when args.Length == 2:
        ContributionCheck.Run(args[1], catalog, files, models);
        break;
    case "test":
        ContributionCheck.SelfTest();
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
        try { (box with { Scope = "private" }).Check(); throw new Exception("private scope"); } catch (RecipeError) { }
        try { (road with { Width = -2 }).Check(); throw new Exception("negative width"); } catch (RecipeError) { }
        Console.WriteLine("OK contribution formats and validation"); break;
    case "serve":
    case "test-api":
        var testing = args[0] == "test-api";
        var host = WebApplication.CreateBuilder(Array.Empty<string>());
        int port = args.Length == 2 ? int.Parse(args[1]) : 5192;
        if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (testing) host.Logging.ClearProviders();
        host.WebHost.UseUrls($"http://127.0.0.1:{(testing ? 0 : port)}");
        host.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = Translation.BodyLimit);
        var app = host.Build();
        app.MapGet("/catalog.json", () => Results.Text(catalog, "application/json"));
        app.MapGet("/models/{id}.json", (string id) => files.TryGetValue(id, out var body) ? Results.Text(body, "application/json") : Results.NotFound());
        app.MapGet("/model.schema.json", () => Results.Text(File.ReadAllText("model.schema.json"), "application/json"));
        app.MapGet("/openapi.json", () => Results.Text(File.ReadAllText("openapi.json"), "application/json"));
        Translation.Map(app);
        if (testing)
        {
            await app.StartAsync();
            try { await ContractTests.Run(app.Urls.Single()); }
            finally { await app.StopAsync(); await app.DisposeAsync(); }
        }
        else app.Run();
        break;
    default:
        Console.Error.WriteLine("Earth list | get ID | build [ID] | region LAT LON KM | validate FILE | translate FILE OUTPUT.glb|OUTPUT.obj | check-pr BASE_SHA | test | test-api | serve [PORT]");
        Environment.ExitCode = 2; break;
}
