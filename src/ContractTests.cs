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

        const string refine = "/v1/refine";
        string sample = File.ReadAllText("examples/refine.json");
        Expect(JsonNode.DeepEquals(Json(sample), spec["paths"]![refine]!["post"]!["requestBody"]!["content"]!["application/json"]!["example"]), "Refine example differs");
        async Task<JsonNode> Refine(string body)
        {
            using var result = await Post(refine, body);
            var text = await result.Content.ReadAsStringAsync();
            Expect(result.IsSuccessStatusCode, "Refine failed: " + text);
            return Json(text);
        }
        var next = await Refine(sample);
        var prior = Json(sample)["model"]!;
        Expect((int)next["version"]! == 2 && next["parts"]!.AsArray().Count == 3 &&
            JsonNode.DeepEquals(prior["parts"]![0], next["parts"]![0]) && (string?)next["parts"]![1]!["color"] == "#52565a", "Untouched geometry or color lost");
        var change = Json(sample);
        change["baseVersion"] = 2;
        change["model"] = next;
        change.AsObject().Remove("additions");
        var gable = change["updates"]![0]!;
        gable["detail"] = 2;
        gable["evidence"]![0]!["view"] = "v2";
        gable["surface"]!["vertices"] = Json("[-5,0,0,5,0,0,0,0,2.1,0,-0.2,0.8]");
        gable["surface"]!["indices"] = Json("[0,1,3,1,2,3,2,0,3]");
        var latest = await Refine(change.ToJsonString());
        Expect((int)latest["version"]! == 3 && latest["parts"]![1]!["evidence"]!.AsArray().Count == 2, "Lost a view");
        using var details = await Post(validate, latest.ToJsonString());
        var observations = Json(await details.Content.ReadAsStringAsync())["observations"];
        Expect(JsonNode.DeepEquals(observations, Json("""{"inferred":1,"outline":0,"detailed":2,"multiView":1,"views":2}""")), "Observation counts");
        await Reject(Set(sample,"baseVersion",2),409,"revision_conflict","/baseVersion",refine);
        await Reject(Set(sample,"modelId","other"),409,"revision_conflict","/modelId",refine);
        await Reject(Set(sample,"photo","data"),422,"unexpected_field","/photo",refine);
        await Reject(sample,415,"unsupported_media_type","",refine,"image/jpeg");
        change["model"] = latest;
        change["baseVersion"] = 3;
        await Reject(change.ToJsonString(),409,"no_new_evidence","/updates/0/evidence",refine);
        gable["evidence"]![0]!["rect"]![0] = .18;
        await Reject(change.ToJsonString(),409,"evidence_conflict","/updates/0/evidence",refine);
        gable["evidence"]![0]!["view"] = "v3";
        gable["detail"] = 1;
        await Reject(change.ToJsonString(),409,"detail_loss","/updates/0/detail",refine);
        gable["detail"] = 2;
        gable["surface"]!["indices"] = Json("[0,1,2]");
        await Reject(change.ToJsonString(),409,"detail_loss","/updates/0/surface",refine);
        gable["key"] = "missing";
        await Reject(change.ToJsonString(),422,"unknown_part","/updates/0/key",refine);
        var damaged = Json(sample);
        damaged["additions"]![0]!["key"] = "masonry";
        await Reject(damaged.ToJsonString(),422,"duplicate_part","/additions/0/key",refine);
        var bad = Json(next.ToJsonString());
        var part = bad["parts"]![1]!;
        part["key"] = "masonry";
        await Reject(bad.ToJsonString(),422,"invalid_recipe","/parts/1/key");
        part["key"] = "gable";
        part["surface"]!["indices"] = Json("[0,1,9]");
        await Reject(bad.ToJsonString(),422,"invalid_recipe","/parts/1/surface/indices");
        part["surface"]!["indices"] = Json("[0,1,1]");
        await Reject(bad.ToJsonString(),422,"invalid_geometry","/parts/1/surface/indices/0");
        part["evidence"]![0]!["rect"] = Json("[0.5,0.1,0.3,0.6]");
        await Reject(bad.ToJsonString(),422,"invalid_recipe","/parts/1/evidence/0/rect");
        part["evidence"]![0]!["view"] = "camera.jpg";
        await Reject(bad.ToJsonString(),422,"invalid_recipe","/parts/1/evidence/0/view");
        part["evidence"]![0]!["view"] = "v1";
        part["evidence"]![0]!["rect"] = Json("[0.01,0.1,0.3,0.6]");
        part["evidence"]![0]!["imageSize"] = Json("[0,1000]");
        await Reject(bad.ToJsonString(),422,"invalid_recipe","/parts/1/evidence/0/imageSize");
        part["evidence"]![0]!["imageSize"] = Json("[1000,1000]");
        await Reject(bad.ToJsonString(),422,"invalid_recipe","/parts/2/evidence");
        part["evidence"]![0]!["gps"] = 0;
        await Reject(bad.ToJsonString(),422,"invalid_recipe","/parts/1/evidence/0/gps");
        using var absent = await client.GetAsync("/models/example-building.json");
        Expect(absent.StatusCode == HttpStatusCode.NotFound, "Refinement registered a model");
        Console.WriteLine("OK refinement, new regions, revision conflicts, retention and privacy");

        foreach (var input in new[] { box, road, latest.ToJsonString(), await client.GetStringAsync("/models/halla-terrain.json") })
        {
            var name = Json(input)["id"]!.GetValue<string>();
            using var check = await Post(validate, input);
            var stats = Json(await check.Content.ReadAsStringAsync());
            int vertices = (int)stats["vertices"]!, faces = (int)stats["triangles"]!;
            using var binary = await Post(translate + "?format=glb", input);
            var bytes = await binary.Content.ReadAsByteArrayAsync();
            Expect(binary.IsSuccessStatusCode && binary.Content.Headers.ContentType?.MediaType == "model/gltf-binary" &&
                binary.Content.Headers.ContentDisposition?.FileName?.Trim('"') == name + "-v" + (int)Json(input)["version"]! + ".glb", "GLB headers");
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
        var full = File.ReadAllText("examples/detail.json");
        Expect(JsonNode.DeepEquals(Json(full),examples["detail"]!["value"]), "Detail example mismatch");
        using (var large = await Post(validate,new string(' ',1024*1024)+full))
            Expect(large.IsSuccessStatusCode,"High detail must work without --large");
        const string preview = "/v1/preview";
        using (var image = await Post(preview,full))
        {
            var png = await image.Content.ReadAsByteArrayAsync();
            Expect(image.IsSuccessStatusCode && image.Content.Headers.ContentType?.MediaType == "image/png" &&
                image.Content.Headers.ContentDisposition == null && png[0]==137 && png[1]==80 &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16))==1280 &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))==896, "Invalid static preview");
            var plain = Json(full);
            plain["parts"]![0]!.AsObject().Remove("finish");
            using var other = await Post(preview,plain.ToJsonString());
            var samePixels = await other.Content.ReadAsByteArrayAsync();
            Expect(png.SequenceEqual(samePixels), "Preview used private high resolution maps");
        }
        await Reject("photo",415,"unsupported_media_type","",preview,"image/jpeg");
        var invalid = Json(full);
        invalid["parts"]![0]!["finish"]="file:///private.png";
        await Reject(invalid.ToJsonString(),422,"invalid_recipe","/parts/0/finish",preview);
        invalid = Json(full);
        invalid["parts"]![2]!["ellipsoids"]![0]![5] = 0;
        await Reject(invalid.ToJsonString(),422,"invalid_recipe","/parts/2/ellipsoids/0");
        invalid["parts"]![2]!["ellipsoids"]=Json("[[0,0,0,16,16,16],[0,0,32,16,16,16],[0,0,64,16,16,16],[0,0,96,16,16,16],[0,0,128,16,16,16],[0,0,160,16,16,16]]");
        await Reject(invalid.ToJsonString(),422,"invalid_recipe","/parts/2");
        using (var glb = await Post(translate+"?format=glb",full))
        {
            var bin = await glb.Content.ReadAsByteArrayAsync();
            int length = BitConverter.ToInt32(bin,12);
            var meta = Json(Encoding.UTF8.GetString(bin,20,length));
            var texture = meta["images"]![0]!;
            Expect(texture["uri"]==null && (string?)texture["mimeType"]=="image/png","Only embedded procedural textures");
            int offset = 28+length+(int)meta["bufferViews"]![(int)texture["bufferView"]!]!["byteOffset"]!;
            Expect(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bin.AsSpan(offset+16))==8192 &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bin.AsSpan(offset+20))==8192,"Missing native texture resolution");
            var primitives = meta["meshes"]![0]!["primitives"]!.AsArray();
            Expect(primitives.Any(p=>p!["attributes"]!["TEXCOORD_0"]!=null), "Missing UVs");
            using var validation = await Post(validate,full);
            int triangles = (int)Json(await validation.Content.ReadAsStringAsync())["triangles"]!;
            Expect(triangles > 10000 && primitives.Sum(p=>(int)meta["accessors"]![(int)p!["indices"]!]!["count"]!) == triangles*3,"Geometry changed at export");
        }
        var globe = Json(await client.GetStringAsync("/models/earth-wgs84.json"));
        globe.AsObject().Remove("segments");
        using (var earth = await Post(validate,globe.ToJsonString()))
            Expect((int)Json(await earth.Content.ReadAsStringAsync())["vertices"]! == 2330642,"Planet should use all longitude samples by default");
        await Reject(Set(globe.ToJsonString(),"tile",Json("[24,0]")),422,"invalid_recipe","/tile");
        await Reject(Set(globe.ToJsonString(),"tile",Json("[0,-1]")),422,"invalid_recipe","/tile");
        var native = Set(globe.ToJsonString(),"tile",Json("[19,4]"));
        await Reject(Set(native,"segments",2160),422,"invalid_recipe","/segments");
        using(var tile = await Post(validate,native))
            Expect((int)Json(await tile.Content.ReadAsStringAsync())["vertices"]! == 901*901,"Native resolution terrain");
        Console.WriteLine("OK full resolution, 8K surfaces, analytic geometry and isolated PNG previews");

        // Synthetic signatures only. No photo fixture is stored or transmitted.
        foreach (string path in new[] { validate, translate+"?format=glb", translate+"?format=obj", preview, refine })
        {
            foreach (string mime in new[] { "image/jpeg", "image/png", "image/webp", "image/heic", "application/octet-stream", "multipart/form-data" })
                await Reject("not a photo",415,"unsupported_media_type","",path,mime);
            using var data = new ByteArrayContent(new byte[] { 255, 216, 255, 224, 0, 16, 74, 70, 73, 70 });
            data.Headers.ContentType = new("application/json");
            using var disguised = await client.PostAsync(path,data);
            Expect((int)disguised.StatusCode == 400, "Raw bytes accepted as JSON");
            var carrier = Json(path == refine ? sample : box);
            var recipe = path == refine ? carrier["model"]! : carrier;
            recipe["source"] = "data:image/png;base64,iVBORw0KGgo=";
            await Reject(carrier.ToJsonString(),422,"invalid_recipe",path == refine ? "/model/source" : "/source",path);
        }
        foreach (var key in new[] { "title","title_en","source","license" })
            await Reject(Set(box,key,"/9j/4AAQSkZJRg=="),422,"invalid_recipe","/"+key);
        await Reject(Set(box,"sourceUrl","https://example.org/?x=data%3Aimage%2Fwebp%3Bbase64%2Cpayload"),422,"invalid_recipe","/sourceUrl");
        var rawObservation = Json(sample);
        rawObservation["updates"]![0]!["evidence"]![0]!["photo"] = "raw";
        await Reject(rawObservation.ToJsonString(),422,"invalid_recipe","/updates/0",refine);
        Console.WriteLine("OK file uploads, multipart, binary headers, inline image data and nested photo fields rejected");
        await Reject("not-json", 400, "invalid_json");
        await Reject("{\"unit\":\"m\"," + box[1..], 400, "invalid_json");
        await Reject("no photo", 415, "unsupported_media_type", type: "image/jpeg");
        // Expect: continue lets Kestrel reject an oversized declaration without a 128 MiB upload.
        using (var tooBig = new HttpRequestMessage(HttpMethod.Post, validate))
        {
            tooBig.Headers.ExpectContinue = true;
            tooBig.Content = new ByteArrayContent(new byte[Translation.BodyLimit + 1]);
            tooBig.Content.Headers.ContentType = new("application/json");
            using var oversized = await client.SendAsync(tooBig);
            Expect((int)oversized.StatusCode == 413 && (string?)Json(await oversized.Content.ReadAsStringAsync())["code"] == "payload_too_large", "Size limit");
        }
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
