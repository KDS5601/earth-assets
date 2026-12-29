using System.Numerics;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

// The read API is also hosted as static files. These operations are local to the consumer.
static class Translation
{
    public const long BodyLimit = 128L * 1024 * 1024;
    public static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false, MaxDepth = 32 };
    public static long RefineLimit(long limit) => 2 * limit + 65536;
    static readonly SemaphoreSlim Slot = new(1, 1);

    public static void Map(WebApplication app, long limit, IReadOnlyDictionary<string, Recipe> catalog)
    {
        app.MapGet("/v1/capabilities", () => AgentApi.Capabilities());
        app.MapGet("/translate.openapi.json", () => Results.Text(File.ReadAllText("translate.openapi.json"), "application/json"));
        foreach(string operation in new[] {"search","parts","geometry","terrain","frames"})
            app.MapPost("/v1/"+operation,(HttpContext context)=>Run(context,operation,limit,catalog));
        app.MapPost("/v1/validate", (HttpContext context) => Run(context, "validate", limit, catalog));
        app.MapPost("/v1/preview", (HttpContext context) => Run(context, "preview", limit, catalog));
        app.MapPost("/v1/translate", (HttpContext context) => Run(context, "translate", limit, catalog));
        app.MapGet("/v1/models/{id}/outlines", async (HttpContext ctx, string id) =>
        {
            ctx.Response.Headers.CacheControl="no-store";
            if (!catalog.TryGetValue(id,out var source))
            {
                await Problem(ctx,404,"not_found","Model not found.","/id");
                return;
            }
            await Slot.WaitAsync(ctx.RequestAborted);
            try {
                var at=ctx.Request.Query["at"];
                if(at.Count>1)throw new RecipeError("invalid_recipe","/at","Provide one date or instant.");
                await SendOutlines(ctx,at.Count==1?Timeline.AsOf(source,at[0]!):source);
            }
            catch(RecipeError e){await Problem(ctx,422,e.Code,e.Message,e.Pointer);}
            finally{Slot.Release();}
        });
        app.MapPost("/v1/outlines", (HttpContext context) => Run(context, "outlines", limit, catalog));
        app.MapPost("/v1/review", (HttpContext context) => Run(context, "review", limit, catalog));
        app.MapPost("/v1/snapshot", (HttpContext context) => Run(context, "snapshot", limit, catalog));
        app.MapPost("/v1/refine", (HttpContext context) => Run(context, "refine", limit, catalog));
    }

    public static Mesh Prepare(Recipe recipe)
    {
        try
        {
            var mesh = Mesh.Create(recipe);
            mesh.Normals();
            return mesh;
        }
        catch (InvalidDataException e) when (e.Message is "Degenerate triangle" or "Invalid normal")
        {
            string pointer = recipe.Kind switch { "building" => "/parts", "road" => "/points", "terrain" => "/km", _ => "" };
            throw new RecipeError("invalid_geometry", pointer, "The model contains a collapsed face. Check dimensions and spacing in metres.");
        }
    }

    public static object Report(Mesh mesh, Recipe recipe)
    {
        static float[] Vec(Vector3 v) => [v.X, v.Y, v.Z];
        var report = new
        {
            valid = true,
            id = recipe.Id,
            version = recipe.Version,
            kind = recipe.Kind,
            unit = "m",
            vertices = mesh.Vertices,
            triangles = mesh.Faces,
            frame = recipe.Kind == "planet" ? "ecef-x-z-minus-y" : "east-up-south",
            bounds = new { min = Vec(mesh.Min), max = Vec(mesh.Max) }
        };
        if(mesh.GroundField!=null)
        {
            var response=JsonSerializer.SerializeToNode(report)!.AsObject();
            response["ground"]=JsonSerializer.SerializeToNode(mesh.GroundField.Stats(recipe));
            return response;
        }
        if (recipe.Parts is not { } parts || !parts.Any(p => p.Key != null)) return report;
        var result = System.Text.Json.JsonSerializer.SerializeToNode(report)!.AsObject();
        var sourceCount=recipe.SourceCounter();
        result["observations"] = JsonSerializer.SerializeToNode(new {
            inferred = parts.Count(p => p.Detail == 0), outline = parts.Count(p => p.Detail == 1),
            detailed = parts.Count(p => p.Detail == 2), multiView = parts.Count(p => sourceCount(p) > 1),
            views = parts.SelectMany(p => p.Evidence ?? []).Select(x => x.View).Distinct().Count()
        });
        return result;
    }

    public static async Task Write(Mesh mesh, Recipe recipe, string format, Stream stream, CancellationToken ct)
    {
        if (format == "obj") await mesh.WriteObj(stream, recipe, ct);
        else if (format == "glb") await stream.WriteAsync(mesh.Glb(recipe), ct);
        else throw new ArgumentException("Unsupported format.");
    }

    static Task Problem(HttpContext ctx, int status, string code, string detail, string pointer = "") =>
        Results.Problem(statusCode: status, type: "about:blank", detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code, ["pointer"] = pointer, ["action"] = AgentApi.Recovery(code) }).ExecuteAsync(ctx);

    static async Task SendOutlines(HttpContext ctx, Recipe source)
    {
        var part=ctx.Request.Query["part"];
        if(part.Count>1 || (part.Count==1 && !Refinement.IsKey(part[0])))
            throw new RecipeError("invalid_recipe","/part","Supply one stable part key.");
        var projected=Outlines.Project(source, part.Count==1?part[0]:null,
            PreviewOptions.FromQuery(ctx.Request.Query),ctx.RequestAborted);
        await ctx.Response.WriteAsJsonAsync(projected,Outlines.Output,ctx.RequestAborted);
    }

    static async Task Run(HttpContext ctx, string operation, long limit, IReadOnlyDictionary<string, Recipe> catalog)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        ctx.Response.Headers.CacheControl = "no-store";
        bool proposal = operation is "refine" or "review";
        long maxBytes = proposal ? RefineLimit(limit) : limit;
        var feature = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = maxBytes;
        if (request.ContentLength > maxBytes)
        {
            await TooLarge(ctx, maxBytes); return;
        }
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mime)
            || !string.Equals(mime.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase)
            || (mime.Charset.HasValue && !string.Equals(mime.Charset.Value?.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase))
            || request.Headers.ContentEncoding.Count != 0)
        {
            await Problem(ctx, 415, "unsupported_media_type", "Send uncompressed UTF-8 application/json model code."); return;
        }
        string? format = null;
        if (operation == "translate")
        {
            var formats = request.Query["format"];
            if (formats.Count != 1 || formats[0] is not ("glb" or "obj"))
            {
                await Problem(ctx, 400, "invalid_format", "Supply format=glb or format=obj exactly once."); return;
            }
            format = formats[0];
        }
        // Bound concurrent parsing as well as geometry generation for large local surfaces.
        await Slot.WaitAsync(ct);
        try
        {
            Recipe recipe;
            Proposal? edits=null;
            using (var doc = await JsonDocument.ParseAsync(request.Body, DocumentOptions, ct))
            {
                var root=doc.RootElement;
                var atFilter=request.Query["at"];
                if(operation is "terrain" or "frames")
                {
                    if(atFilter.Count>1 || (operation=="frames" && atFilter.Count>0))
                        throw new RecipeError("invalid_recipe","/at","Only terrain queries support one at value.");
                    object answer=operation=="frames"?Video.Normalize(root):GroundReview.Sample(root,catalog,atFilter.Count==1?atFilter[0]:null);
                    await ctx.Response.WriteAsJsonAsync(answer,Outlines.Output,ct);
                    return;
                }
                if(operation is "search" or "parts" or "geometry")
                {
                    if(atFilter.Count>1 || (operation=="search" && atFilter.Count>0))
                        throw new RecipeError("invalid_recipe","/at","Use one date on part or geometry reads.");
                    Recipe Select(string id,int version){
                        var m=AgentApi.Resolve(catalog,id,version);
                        return atFilter.Count==1? Timeline.AsOf(m,atFilter[0]!) : m;
                    }
                    object result;
                    if(operation=="search")result=AgentApi.Search(catalog,AgentApi.Read<ModelSearch>(root));
                    else if(operation=="parts")
                    {
                        var q=AgentApi.Read<PartQuery>(root);
                        result=AgentApi.Parts(Select(q.ModelId,q.BaseVersion),q);
                    }
                    else
                    {
                        var q=AgentApi.Read<GeometryQuery>(root);
                        result=AgentApi.Geometry(Select(q.ModelId,q.BaseVersion),q);
                    }
                    await ctx.Response.WriteAsJsonAsync(result,ct);
                    return;
                }
                if (proposal) edits = Refinement.Propose(root, catalog:catalog, reviewOnly:operation=="review");
                if(edits!=null) recipe=edits.Candidate;
                else if(root.ValueKind==JsonValueKind.Object && root.TryGetProperty("modelId",out _))
                {
                    var reference=AgentApi.Read<ModelReference>(root);
                    recipe=AgentApi.Resolve(catalog,reference.ModelId,reference.BaseVersion);
                }
                else recipe=Recipe.Parse(root);
            }
            var at=request.Query["at"];
            if (at.Count!=0 || operation=="snapshot")
            {
                if (proposal || at.Count!=1 || string.IsNullOrWhiteSpace(at[0]))
                {
                    await Problem(ctx,422,"invalid_recipe","Provide one date or timestamp only for snapshot, validation, preview or translation.","/at");
                    return;
                }
                recipe=Timeline.AsOf(recipe,at[0]!);
            }
            if (operation=="outlines")
            {
                await SendOutlines(ctx,recipe);
                return;
            }
            var preview = operation == "preview" ? PreviewOptions.FromQuery(request.Query) : default;
            var mesh = Prepare(recipe);
            if (proposal || operation=="snapshot")
            {
                var json = JsonSerializer.SerializeToUtf8Bytes(recipe, Recipe.Options);
                if (json.Length > limit)
                {
                    await Problem(ctx, 413, "payload_too_large", "The new model exceeds the translation limit. Split large scenes into separate models.");
                    return;
                }
                if(operation=="review")
                {
                    await ctx.Response.WriteAsJsonAsync(edits!.Report(mesh),ct);
                    return;
                }
                ctx.Response.ContentType = "application/json";
                await ctx.Response.Body.WriteAsync(json, ct);
                return;
            }
            if (operation == "preview")
            {
                var png = Preview.Render(mesh,recipe,preview,ct);
                ctx.Response.ContentType = "image/png";
                await ctx.Response.Body.WriteAsync(png, ct);
                return;
            }
            if (format is null)
            {
                await ctx.Response.WriteAsJsonAsync(Report(mesh, recipe), ct);
                return;
            }
            ctx.Response.Headers.ContentDisposition = $"attachment; filename=\"{recipe.Id}-v{recipe.Version}.{format}\"";
            ctx.Response.ContentType = format == "glb" ? "model/gltf-binary" : "model/obj";
            await Write(mesh, recipe, format, ctx.Response.Body, ct);
        }
        catch (BadHttpRequestException err) when (err.StatusCode == 413) { await TooLarge(ctx, maxBytes); }
        catch (JsonException) { await Problem(ctx, 400, "invalid_json", "Expected JSON with unique object keys and at most 32 nested levels."); }
        catch (RecipeError e)
        {
            int status = e.Code == "not_found" ? 404 : e.Code is "revision_conflict" or "detail_loss" or "evidence_conflict" or "no_new_evidence" or "time_conflict" or "alignment_conflict" ? 409 : 422;
            await Problem(ctx, status, e.Code, e.Message, e.Pointer);
        }
        finally { Slot.Release(); }
    }
    static Task TooLarge(HttpContext context, long limit)
    {
        // Kestrel cannot drain a request that exceeds its body limit. Don't return
        // this HTTP/1.x connection to a client pool with unread bytes pending.
        if (context.Request.Protocol.StartsWith("HTTP/1.", StringComparison.Ordinal))
            context.Response.Headers.Connection = "close";
        return Problem(context, 413, "payload_too_large", $"This local operation accepts up to {limit} bytes.");
    }
}
