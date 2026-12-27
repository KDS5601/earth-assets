using System.Numerics;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

// The read API is also hosted as static files. These operations are local to the consumer.
static class Translation
{
    public const long BodyLimit = 1024 * 1024;
    public static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false, MaxDepth = 32 };
    static readonly SemaphoreSlim Slot = new(1, 1);

    public static void Map(WebApplication app)
    {
        app.MapGet("/translate.openapi.json", () => Results.Text(File.ReadAllText("translate.openapi.json"), "application/json"));
        app.MapPost("/v1/validate", (HttpContext context) => Run(context, false));
        app.MapPost("/v1/translate", (HttpContext context) => Run(context, true));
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
        return new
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
    }

    public static async Task Write(Mesh mesh, Recipe recipe, string format, Stream stream, CancellationToken ct)
    {
        if (format == "obj") await mesh.WriteObj(stream, recipe, ct);
        else if (format == "glb") await stream.WriteAsync(mesh.Glb(recipe), ct);
        else throw new ArgumentException("Unsupported format.");
    }

    static Task Problem(HttpContext ctx, int status, string code, string detail, string pointer = "") =>
        Results.Problem(statusCode: status, type: "about:blank", detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code, ["pointer"] = pointer }).ExecuteAsync(ctx);

    static async Task Run(HttpContext ctx, bool translate)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        ctx.Response.Headers.CacheControl = "no-store";
        if (request.ContentLength is > BodyLimit)
        {
            await TooLarge(ctx); return;
        }
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mime)
            || !string.Equals(mime.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase)
            || (mime.Charset.HasValue && !string.Equals(mime.Charset.Value?.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase))
            || request.Headers.ContentEncoding.Count != 0)
        {
            await Problem(ctx, 415, "unsupported_media_type", "Send uncompressed UTF-8 application/json model code."); return;
        }
        string? format = null;
        if (translate)
        {
            var formats = request.Query["format"];
            if (formats.Count != 1 || formats[0] is not ("glb" or "obj"))
            {
                await Problem(ctx, 400, "invalid_format", "Supply format=glb or format=obj exactly once."); return;
            }
            format = formats[0];
        }
        Recipe recipe;
        try
        {
            using var doc = await JsonDocument.ParseAsync(request.Body, DocumentOptions, ct);
            recipe = Recipe.Parse(doc.RootElement);
        }
        catch (BadHttpRequestException err) when (err.StatusCode == 413) { await TooLarge(ctx); return; }
        catch (JsonException) { await Problem(ctx, 400, "invalid_json", "Expected JSON with unique object keys and at most 32 nested levels."); return; }
        catch (RecipeError e) { await Problem(ctx, 422, e.Code, e.Message, e.Pointer); return; }

        // Only one potentially planet-sized mesh is in memory at once.
        await Slot.WaitAsync(ct);
        try
        {
            Mesh mesh;
            try { mesh = Prepare(recipe); }
            catch (RecipeError e) { await Problem(ctx, 422, e.Code, e.Message, e.Pointer); return; }
            if (format is null)
            {
                await ctx.Response.WriteAsJsonAsync(Report(mesh, recipe), ct);
                return;
            }
            ctx.Response.Headers.ContentDisposition = $"attachment; filename=\"{recipe.Id}-v{recipe.Version}.{format}\"";
            ctx.Response.ContentType = format == "glb" ? "model/gltf-binary" : "model/obj";
            await Write(mesh, recipe, format, ctx.Response.Body, ct);
        }
        finally { Slot.Release(); }
    }
    static Task TooLarge(HttpContext context)
    {
        // Kestrel cannot drain a request that exceeds its body limit. Don't return
        // this HTTP/1.x connection to a client pool with unread bytes pending.
        if (context.Request.Protocol.StartsWith("HTTP/1.", StringComparison.Ordinal))
            context.Response.Headers.Connection = "close";
        return Problem(context, 413, "payload_too_large", "The local v1 service accepts up to 1048576 bytes.");
    }
}
