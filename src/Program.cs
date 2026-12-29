using System.Text.Json;

if (args is ["import-world", var tiff])
{
    WorldGrid.Import(tiff);
    return;
}

if (args is ["mcp"])
{
    // Resolve the trusted checkout from the compiled out/Earth.dll location.
    var root=Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.FullName;
    if(File.Exists(Path.Combine(root,"catalog.json"))) Directory.SetCurrentDirectory(root);
}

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
Mesh.RegisteredGround = new GroundCatalog(models.Values);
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
    case "world-tile" when args.Length == 3:
        int col = int.Parse(args[1]), row = int.Parse(args[2]);
        Build(models["earth-wgs84"] with { Id = $"earth-wgs84-{col}-{row}", Segments = 0, Tile = [col,row] });
        break;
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
        var patch = models["seoul-terrain"] with { Id = "custom-region", Title = "Local terrain", Title_en = "Local terrain",
            Lat = lat, Lon = lon, Km = size, Grid=Ground.Native, Captures=null, Corrections=null };
        Build(patch); break;
    case "frames" when args.Length == 2:
    case "terrain" when args.Length == 2:
    case "validate" when args.Length == 2:
    case "preview" when args.Length >= 3:
    case "translate" when args.Length == 3:
    case "outlines" when args.Length >= 3:
    case "review" when args.Length is 2 or 3:
    case "snapshot" when args.Length == 4:
    case "refine" when args.Length is 3 or 4:
        try
        {
            PreviewOptions preview=default;
            if(args[0] is "preview" or "outlines")
            {
                int end=args.Length;
                while(end>2 && args[end-1].StartsWith("--",StringComparison.Ordinal))
                {
                    preview=args[--end] switch
                    {
                        "--front" when preview.Front==null => preview with {Front=true},
                        "--oblique" when preview.Front==null => preview with {Front=false},
                        "--compact" when !preview.Compact => preview with {Compact=true},
                        _ => throw new ArgumentException("Use --compact and one of --oblique or --front after the output path.")
                    };
                }
                if(end!=3 && !(args[0]=="outlines" && end==4))
                    throw new ArgumentException("Expected an input, optional part key for outlines, and output path.");
                args=args[..end];
            }
            using var request = JsonDocument.Parse(File.ReadAllBytes(args[1]), Translation.DocumentOptions);
            if(args[0] is "frames" or "terrain")
            {
                var result=args[0]=="frames"?Video.Normalize(request.RootElement):GroundReview.Sample(request.RootElement,models,null);
                Console.WriteLine(JsonSerializer.Serialize(result,Outlines.Output));
                break;
            }
            bool separate = args[0]=="refine" && args.Length==4 || args[0]=="review" && args.Length==3;
            using var edits = separate ? JsonDocument.Parse(File.ReadAllBytes(args[2]), Translation.DocumentOptions) : null;
            var proposal = args[0] is "refine" or "review"
                ? Refinement.Propose(edits?.RootElement ?? request.RootElement, separate ? request.RootElement : null, models, reviewOnly:args[0]=="review") : null;
            var draft = proposal?.Candidate ?? Recipe.Parse(request.RootElement);
            if (args[0]=="snapshot") draft=Timeline.AsOf(draft,args[2]);
            if (args[0]=="outlines")
            {
                var lines=Outlines.Project(draft,args.Length==4?args[2]:null,preview);
                if(!args[^1].EndsWith(".json",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Use a .json output path.");
                await using var file=new FileStream(args[^1],FileMode.CreateNew,FileAccess.Write);
                await JsonSerializer.SerializeAsync(file,lines,Outlines.Output);
                break;
            }
            var mesh = Translation.Prepare(draft);
            if (args[0]=="review") { Console.WriteLine(JsonSerializer.Serialize(proposal!.Report(mesh),new JsonSerializerOptions(JsonSerializerDefaults.Web))); break; }
            if (args[0] is "refine" or "snapshot")
            {
                if (!args[^1].EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use a .json output path.");
                await using var output = new FileStream(args[^1], FileMode.CreateNew, FileAccess.Write);
                await JsonSerializer.SerializeAsync(output, draft, Recipe.Options);
            }
            if (args[0] == "preview")
            {
                if (args[2] != "-" && !args[2].EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use a .png output path or - for stdout.");
                var bytes = Preview.Render(mesh, draft, preview);
                if (args[2] == "-")
                {
                    await Console.OpenStandardOutput().WriteAsync(bytes);
                    break;
                }
                await using var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write);
                await output.WriteAsync(bytes);
            }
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
    case "mcp" when args.Length==1:
    case "serve":
    case "test-api":
        var testing = args[0] == "test-api";
        var mcp = args[0] == "mcp";
        var host = WebApplication.CreateBuilder(Array.Empty<string>());
        bool large = !testing && args[^1] == "--large";
        // --large remains a compatible alias for the full-detail default.
        long limit = Translation.BodyLimit;
        int argumentCount = args.Length - (large ? 1 : 0);
        if (argumentCount > 2) throw new ArgumentException("serve [PORT] [--large]");
        int port = argumentCount == 2 ? int.Parse(args[1]) : 5192;
        if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (testing || mcp) host.Logging.ClearProviders();
        host.WebHost.UseUrls($"http://127.0.0.1:{(testing || mcp ? 0 : port)}");
        host.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = Translation.RefineLimit(limit));
        var app = host.Build();
        app.MapGet("/catalog.json", () => Results.Text(catalog, "application/json"));
        app.MapGet("/models/{id}.json", (string id) => files.TryGetValue(id, out var body) ? Results.Text(body, "application/json") : Results.NotFound());
        app.MapGet("/model.schema.json", () => Results.Text(File.ReadAllText("model.schema.json"), "application/json"));
        app.MapGet("/openapi.json", () => Results.Text(File.ReadAllText("openapi.json"), "application/json"));
        Translation.Map(app, limit, models);
        if (testing || mcp)
        {
            await app.StartAsync();
            try {
                if(mcp)await AgentMcp.Run(app.Urls.Single());
                else await ContractTests.Run(app.Urls.Single());
            }
            finally { await app.StopAsync(); await app.DisposeAsync(); }
        }
        else app.Run();
        break;
    default:
        Console.Error.WriteLine("Earth list | get ID | build [ID] | region LAT LON KM | world-tile COL ROW | import-world FILE | terrain REQUEST | frames REQUEST | validate FILE | preview FILE OUTPUT.png|- [--compact] [--front|--oblique] | translate FILE OUTPUT.glb|OUTPUT.obj | outlines FILE [PART] OUTPUT.json [--compact] [--front|--oblique] | review [MODEL] REQUEST | snapshot MODEL AT OUTPUT.json | refine [MODEL] REQUEST OUTPUT.json | check-pr BASE_SHA | test | test-api | mcp | serve [PORT] [--large]");
        Environment.ExitCode = 2; break;
}
