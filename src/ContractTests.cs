using System.Net;
using System.Text;
using System.Text.Json.Nodes;

static class ContractTests
{
    // Exercise the actual HTTP surface on a free loopback port, without Git or external services.
    public static async Task Run(string url)
    {
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(url) };
        void Expect(bool pass, string reason) { if (!pass) throw new Exception(reason); }
        JsonNode Json(string input) => JsonNode.Parse(input)!;
        var spec = Json(await client.GetStringAsync("/translate.openapi.json"));
        var schema = Json(await client.GetStringAsync("/model.schema.json"));
        schema.AsObject().Remove("$schema");
        schema.AsObject().Remove("$id");
        Expect(JsonNode.DeepEquals(schema, spec["components"]!["schemas"]!["Model"]), "Bundled model schema differs");
        var examples = spec["components"]!["requestBodies"]!["ModelInput"]!["content"]!["application/json"]!["examples"]!;
        var box = File.ReadAllText("examples/building.json");
        var road = File.ReadAllText("examples/road.json");
        foreach (var input in new[] { box, road, await client.GetStringAsync("/models/halla-terrain.json"), await client.GetStringAsync("/models/earth-wgs84.json") })
        {
            var doc = Json(input); var kind = doc["kind"]!.GetValue<string>();
            Expect(JsonNode.DeepEquals(doc, examples[kind]!["value"]), "Example mismatch " + kind);
        }
        Console.WriteLine("OK discovery, published recipes and schema parity");

        async Task<HttpResponseMessage> Post(string path, string body, string type = "application/json")
        {
            using var data = new StringContent(body, Encoding.UTF8, type);
            var response = await client.PostAsync(path, data);
            Expect(response.Headers.CacheControl?.NoStore == true, "Expected no-store");
            return response;
        }
        const string validate = "/v1/validate", translate = "/v1/translate";
        async Task Reject(string input, int status, string code, string pointer = "", string path = validate, string type = "application/json")
        {
            using var res = await Post(path, input, type);
            var body = await res.Content.ReadAsStringAsync();
            Expect((int)res.StatusCode == status && res.Content.Headers.ContentType?.MediaType == "application/problem+json",
                $"Expected {status} {code}, got {res.StatusCode}: {body[..Math.Min(150, body.Length)]}");
            var error = Json(body);
            Expect((int)error["status"]! == status && (string?)error["code"] == code && (string?)error["pointer"] == pointer, "Wrong problem " + body);
        }
        string Set(string src, string field, JsonNode? value)
        {
            var node = Json(src); node[field] = value; return node.ToJsonString();
        }
        using var valid = await Post(validate, box);
        var report = Json(await valid.Content.ReadAsStringAsync());
        var example = spec["paths"]![validate]!["post"]!["responses"]!["200"]!["content"]!["application/json"]!["example"];
        Expect(valid.IsSuccessStatusCode && JsonNode.DeepEquals(report, example), "Building validation differs from OpenAPI");
        using var read = await client.GetAsync("/catalog.json");
        Expect(read.IsSuccessStatusCode, "Catalog lookup failed");
        using var missing = await client.GetAsync("/models/example-building.json");
        Expect(missing.StatusCode == HttpStatusCode.NotFound, "Validation must not register a model");

        foreach (var input in new[] { box, road, await client.GetStringAsync("/models/halla-terrain.json") })
        {
            var name = Json(input)["id"]!.GetValue<string>();
            using var check = await Post(validate, input);
            var stats = Json(await check.Content.ReadAsStringAsync());
            int vertices = (int)stats["vertices"]!, faces = (int)stats["triangles"]!;
            using var binary = await Post(translate + "?format=glb", input);
            var bytes = await binary.Content.ReadAsByteArrayAsync();
            Expect(binary.IsSuccessStatusCode && binary.Content.Headers.ContentType?.MediaType == "model/gltf-binary" &&
                binary.Content.Headers.ContentDisposition?.FileName?.Trim('"') == name + "-v1.glb", "GLB headers");
            Expect(BitConverter.ToInt32(bytes) == 0x46546c67 && BitConverter.ToInt32(bytes, 4) == 2 &&
                BitConverter.ToInt32(bytes, 8) == bytes.Length, "GLB header");
            var gltf = Json(Encoding.UTF8.GetString(bytes, 20, BitConverter.ToInt32(bytes, 12)));
            Expect((int)gltf["accessors"]![0]!["count"]! == vertices && (int)gltf["accessors"]![3]!["count"]! == faces * 3, "GLB counts");
            using var text = await Post(translate + "?format=obj", input);
            Expect(text.IsSuccessStatusCode && text.Content.Headers.ContentType?.MediaType == "model/obj", "OBJ headers");
            var lines = (await text.Content.ReadAsStringAsync()).Split('\n');
            var points = lines.Where(x => x.StartsWith("v ")).ToArray();
            var tris = lines.Where(x => x.StartsWith("f ")).ToArray();
            Expect(points.Length == vertices && tris.Length == faces, "OBJ counts");
            // Compare all coordinates and triangle indices, including OBJ's one-based offsets.
            int start = 28 + BitConverter.ToInt32(bytes, 12);
            for (int i = 0; i < points.Length; i++)
            {
                var xyz = points[i].Split(' ');
                for (int k = 0; k < 3; k++) Expect(float.Parse(xyz[k + 1], System.Globalization.CultureInfo.InvariantCulture) == BitConverter.ToSingle(bytes, start + (3 * i + k) * 4), "Coordinate mismatch");
            }
            int indexStart = start + (int)gltf["bufferViews"]![3]!["byteOffset"]!;
            for (int i = 0; i < tris.Length; i++)
            {
                var face = tris[i].Split(' ');
                for (int k = 0; k < 3; k++) Expect(int.Parse(face[k + 1]) == 1 + BitConverter.ToInt32(bytes, indexStart + (3 * i + k) * 4), "Index mismatch");
            }
            Console.WriteLine($"OK {name}, validation = GLB = OBJ ({vertices} vertices, {faces} faces)");
        }
        await Reject("not-json", 400, "invalid_json");
        await Reject("{\"unit\":\"m\"," + box[1..], 400, "invalid_json");
        await Reject("no photo", 415, "unsupported_media_type", type: "image/jpeg");
        await Reject(new string(' ', (int)Translation.BodyLimit + 1), 413, "payload_too_large");
        await Reject(box, 400, "invalid_format", path: translate);
        await Reject(box, 400, "invalid_format", path: translate + "?format=glb&format=obj");
        await Reject(box, 400, "invalid_format", path: translate + "?format=exe");
        await Reject(Set(box, "scope", "private"), 422, "invalid_recipe", "/scope");
        await Reject(Set(box, "unit", "cm"), 422, "invalid_recipe", "/unit");
        await Reject(Set(box, "version", "1"), 422, "invalid_recipe", "/version");
        await Reject(Set(box, "sourceUrl", "file:///example"), 422, "invalid_recipe", "/sourceUrl");
        await Reject(Set(box, "lat", 91), 422, "invalid_recipe", "/lat");
        await Reject(Set(box, "width", 3), 422, "unexpected_field", "/width");
        await Reject(Set(box, "parts", Json("[null]")), 422, "invalid_recipe", "/parts/0/center");
        await Reject(Set(box, "photo", "private"), 422, "unexpected_field", "/photo");
        await Reject(Set(box, "id", "../unsafe"), 422, "invalid_recipe", "/id");
        await Reject(Set(road, "width", -3), 422, "invalid_recipe", "/width");
        await Reject(Set(road, "points", Json("[[0,0,0],[0,0,2]]")), 422, "invalid_geometry", "/points/1", translate + "?format=obj");
        await Reject(Set(road, "points", Json("[[0,0,0],[1,0,0],[0,0,0]]")), 422, "invalid_geometry", "/points/1");
        var incomplete = Json(box); incomplete.AsObject().Remove("source");
        await Reject(incomplete.ToJsonString(), 422, "required", "/source");
        Console.WriteLine("OK invalid inputs, privacy, revision types, content type, size and geometry");
    }
}
