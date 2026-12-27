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
        Expect(JsonNode.DeepEquals(Json(sample), spec["paths"]![refine]!["post"]!["requestBody"]!["content"]!["application/json"]!["examples"]!["building"]!["value"]), "Refine example differs");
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
        void CheckPng(byte[] data, int width, int height)
        {
            Expect(data.Length>33 && data[0]==137 && data[1]==80 &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16))==width &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20))==height &&
                data[24]==8 && data[25]==2, "Unexpected PNG resolution or color mode");
        }
        foreach(var route in new[]{preview,"/v1/outlines","/v1/models/{id}/outlines"})
        {
            var parameters=spec["paths"]![route]![route.Contains("{id}")?"get":"post"]!["parameters"]!.AsArray();
            foreach(var (key,standard) in new[]{("resolution","full"),("view","auto")})
                Expect((string?)parameters.Single(p=>(string?)p!["name"]==key)!["schema"]!["default"]==standard,
                    $"Wrong {key} default for {route}");
        }
        using (var image = await Post(preview,full))
        {
            var png = await image.Content.ReadAsByteArrayAsync();
            Expect(image.IsSuccessStatusCode && image.Content.Headers.ContentType?.MediaType == "image/png" &&
                image.Content.Headers.ContentDisposition == null,"Invalid static preview");
            CheckPng(png,4000,2800);
            var plain = Json(full);
            plain["parts"]![0]!.AsObject().Remove("finish");
            using var other = await Post(preview+"?resolution=full&view=auto",plain.ToJsonString());
            var samePixels = await other.Content.ReadAsByteArrayAsync();
            Expect(png.SequenceEqual(samePixels), "Preview used private high resolution maps");
        }
        using(var small=await Post(preview+"?resolution=compact",box))
        using(var front=await Post(preview+"?resolution=compact&view=front",box))
        {
            var a=await small.Content.ReadAsByteArrayAsync();
            var b=await front.Content.ReadAsByteArrayAsync();
            CheckPng(a,1280,896);
            CheckPng(b,1280,896);
            Expect(!a.SequenceEqual(b),"Camera selection ignored");
        }
        foreach(var route in new[]{preview,"/v1/outlines"})
        {
            await Reject(box,422,"invalid_recipe","/resolution",route+"?resolution=unbounded");
            await Reject(box,422,"invalid_recipe","/resolution",route+"?resolution=compact&resolution=full");
            await Reject(box,422,"invalid_recipe","/view",route+"?view=");
            await Reject(box,422,"invalid_recipe","/view",route+"?view=front&view=front");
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

        const string review="/v1/review", snapshot="/v1/snapshot";
        var dated=File.ReadAllText("examples/observations.json");
        Expect(JsonNode.DeepEquals(Json(dated),spec["paths"]![review]!["post"]!["requestBody"]!["content"]!["application/json"]!["example"]), "Timeline example mismatch");
        using (var diff=await Post(review,dated))
        {
            var reportJson=Json(await diff.Content.ReadAsStringAsync());
            Expect(diff.IsSuccessStatusCode && (bool)reportJson["reviewRequired"]! && !(bool)reportJson["autoMerge"]!, "Review must not merge");
            var byKey=reportJson["edits"]!.AsArray().ToDictionary(e=>(string)e!["key"]!);
            Expect(!(bool)byKey["wall"]!["geometryChanged"]! && (bool)byKey["panel"]!["geometryChanged"]!, "Shape comparison");
            Expect((int)byKey["wall"]!["proposed"]!["viewCount"]! == 2 && reportJson["captures"]!.AsArray().Count==3, "Review lost metadata");
        }
        var revised=await Refine(dated);
        var revisedText=revised.ToJsonString();
        Expect((string)revised["history"]![0]!["part"]!["color"]! == "#b0362b", "Missing previous state");
        Expect((int)revised["version"]! == 2 && revised["parts"]![0]!["evidence"]!.AsArray().Count == 2, "Confirmation overwrote part");
        foreach(var (moment,expected) in new[]{("2025-07-15T03:59:59Z","#b0362b"),("2025-07-15T04:00:00Z","#226483"),("2025-07-15T13:00:00%2B09:00","#226483")})
        {
            using var snap=await Post(snapshot+"?at="+moment,revisedText);
            var shot=Json(await snap.Content.ReadAsStringAsync());
            Expect(snap.IsSuccessStatusCode && (string?)shot["parts"]![1]!["color"] == expected && shot["history"]==null, "Time selection failed "+moment);
            if(expected=="#b0362b")Expect(shot["captures"]!.AsArray().Count==2,"Future observation leaked");
        }
        using (var earlier=await Post(translate+"?format=glb&at=2025-05-04",revisedText))
        {
            var bin=await earlier.Content.ReadAsByteArrayAsync();
            var meta=Json(Encoding.UTF8.GetString(bin,20,BitConverter.ToInt32(bin,12)));
            var coverage=meta["nodes"]![0]!["extras"]!["coverage"]!.AsArray();
            Expect((int)coverage[0]!["views"]! == 1 && coverage.Sum(e=>(int)e!["triangles"]!)==36,"Coverage lost in GLB");
        }
        var late=Json("""
          {"modelId":"example-building","baseVersion":2,
           "captures":[{"view":"v4","timeSource":"exif","imageSize":[900,800],"capturedAt":"2025-06-08T11:00:00Z"}],
           "confirmations":[{"key":"panel","evidence":[{"view":"v4","rect":[0,0,1,1]}]}]}
          """);
        late["model"]=Json(revisedText);
        var historic=await Refine(late.ToJsonString());
        Expect(historic["history"]![0]!["part"]!["evidence"]!.AsArray().Count==2 &&
            historic["parts"]![1]!["evidence"]!.AsArray().Count==1, "Late photo assigned to the wrong era");
        await Reject(revisedText,422,"no_observations","/at",snapshot+"?at=2022-02-01");
        await Reject(revisedText,422,"invalid_recipe","/at",snapshot);
        await Reject(revisedText,422,"invalid_recipe","/at",snapshot+"?at=2025-06-01T12:00:00");
        var invalidTime=Json(dated);
        invalidTime["captures"]![1]!["capturedAt"]="2025-02-02T12:10:00Z";
        await Reject(invalidTime.ToJsonString(),409,"time_conflict","/changes/0/evidence",review);
        invalidTime["captures"]![1]!["capturedAt"]="2025-02-02T12:10:00";
        await Reject(invalidTime.ToJsonString(),422,"invalid_recipe","/captures/1/capturedAt",refine);
        var redacted=Json(dated);
        redacted["captures"]![1]!.AsObject().Remove("capturedAt");
        redacted["captures"]![1]!["capturedOn"]="2025-07-15";
        await Reject(redacted.ToJsonString(),409,"time_conflict","/changes/0",refine);
        var oldDay=Json(dated);
        var firstCapture=oldDay["model"]!["captures"]![0]!;
        firstCapture.AsObject().Remove("capturedAt");
        firstCapture["capturedOn"]="2025-05-03";
        var datedNext=await Refine(oldDay.ToJsonString());
        Expect(datedNext["history"]!.AsArray().Count==1,"An unambiguous old date was rejected");
        firstCapture["capturedOn"]="2025-07-15";
        await Reject(oldDay.ToJsonString(),409,"time_conflict","/changes/0",review);
        foreach(var key in new[]{"photo","filename","gps","serial","rawExif"})
        {
            var unauthorised=Json(dated);
            unauthorised["captures"]![0]![key]="excluded";
            await Reject(unauthorised.ToJsonString(),422,"invalid_recipe","/captures/0",review);
        }
        var stale=Json(dated);
        stale["captures"]![1]!["view"]="v1";
        await Reject(stale.ToJsonString(),409,"evidence_conflict","/captures/1/view",review);
        Console.WriteLine("OK review without publication, evidence-only updates, history, time zones and delayed observations");
        const string linesPath="/v1/outlines";
        var traced=Json(dated);
        var polygon=Json("[[0.1,0.1],[0.9,0.1],[0.9,0.8],[0.1,0.8]]");
        traced["model"]!["parts"]![0]!["evidence"]![0]!["outline"]=polygon;
        var tracedNext=await Refine(traced.ToJsonString());
        using(var res=await Post(linesPath+"?part=wall",tracedNext.ToJsonString()))
        {
            var answer=Json(await res.Content.ReadAsStringAsync());
            var wall=answer["parts"]![0]!;
            Expect((int)answer["width"]! == 4000 && (int)answer["height"]! == 2800 &&
                (string?)answer["view"]=="oblique","Default outline grid");
            Expect(res.IsSuccessStatusCode && (bool)answer["isolated"]! && (bool)wall["visible"]! &&
                (string?)wall["projectionSource"]=="model" && (string?)wall["basis"]=="observed-outline" &&
                wall["paths"]!.AsArray().Count>0 && JsonNode.DeepEquals(wall["observations"]![0]!["outline"],polygon),
                "Tracings and model projections must remain distinct");
            foreach(var loop in wall["paths"]!.AsArray())
                Expect(loop!.AsArray().Count>=6 && loop.AsArray().Count%2==0,"Expected closed contours");
        }
        using(var raw=await client.GetAsync("/v1/models/cn-cq-shibati-lantern-court/outlines?part=22-marquee-ink&resolution=compact&view=front"))
        {
            var answer=Json(await raw.Content.ReadAsStringAsync());
            Expect((int)answer["width"]! == 1280 && (int)answer["height"]! == 896 &&
                (string?)answer["view"]=="front","Compact front outline grid");
            Expect(raw.IsSuccessStatusCode && (string?)answer["parts"]![0]!["key"]=="22-marquee-ink"
                && answer["captures"]!.AsArray().Count==1,"Requested a single registered component");
        }
        var interior=Json(box);
        interior["scope"]="shared";
        interior["parts"]=Json("""[{"key":"panel","center":[0,0,1],"size":[1,0.1,1]},{"key":"ceiling","center":[0,0,2],"size":[8,8,0.1]}]""");
        using(var indoor=await Post(linesPath,interior.ToJsonString()))
        using(var overhead=await Post(linesPath+"?view=oblique",interior.ToJsonString()))
        {
            var cutaway=Json(await indoor.Content.ReadAsStringAsync());
            var above=Json(await overhead.Content.ReadAsStringAsync());
            Expect(indoor.IsSuccessStatusCode && (string?)cutaway["view"]=="front" &&
                (bool)cutaway["parts"]![0]!["visible"]! && !(bool)above["parts"]![0]!["visible"]!,
                "Shared interior should be visible from the front and occluded from above");
        }
        using(var badSize=await client.GetAsync("/v1/models/cn-cq-shibati-lantern-court/outlines?resolution="))
            Expect((int)badSize.StatusCode==422,"Empty resolution");
        // The panel must stay connected across bands. A corner covered by only
        // one of four samples can lose a single pixel to the background.
        var upright=Json(box);
        upright["parts"]=Json("""[{"key":"panel","center":[0,0,0],"size":[1,0.1,2]}]""");
        foreach(var (size,w,h) in new[]{("compact",1280,896),("full",4000,2800)})
        {
            using var raw=await Post(linesPath+"?view=front&resolution="+size,upright.ToJsonString());
            var lines=Json(await raw.Content.ReadAsStringAsync());
            var rings=lines["parts"]![0]!["paths"]!.AsArray();
            Expect((int)lines["width"]! == w && (int)lines["height"]! == h &&
                rings.Count==1,"Unexpected seams in the front projection");
            var pts=rings[0]!.AsArray().Select(x=>(int)x!).ToArray();
            var xs=pts.Where((_,i)=>i%2==0);
            var ys=pts.Where((_,i)=>i%2==1);
            for(int i=0;i<pts.Length;i+=2)
                Expect(Math.Min(pts[i]-xs.Min(),xs.Max()-pts[i])<=1 &&
                    Math.Min(pts[i+1]-ys.Min(),ys.Max()-pts[i+1])<=1,"Unexpected break inside a straight edge");
            Expect(Math.Abs(xs.Max()-xs.Min()-.465*h)<=1 && Math.Abs(ys.Max()-ys.Min()-.93*h)<=1 &&
                Math.Abs(xs.Min()+xs.Max()-w)<=1 && Math.Abs(ys.Min()+ys.Max()-h)<=1,"Contour bounds");
        }
        using(var missingId=await client.GetAsync("/v1/models/unknown-id/outlines"))
            Expect((int)missingId.StatusCode==404,"Missing catalogue model");
        traced["model"]!["parts"]![0]!["evidence"]![0]!["outline"]![0]![0]=.01;
        await Reject(traced.ToJsonString(),422,"invalid_recipe","/model/parts/0/evidence/0/outline",review);
        await Reject(revisedText,422,"unknown_part","/part",linesPath+"?part=missing");
        await Reject(road,422,"invalid_kind","/kind",linesPath);
        var layers=Json(box);
        var back=Json("""{"key":"back","center":[0,0,3],"size":[1,1,1]}""");
        layers["parts"]!.AsArray().Add(back);
        using(var res=await Post(linesPath,layers.ToJsonString()))
        {
            var answer=Json(await res.Content.ReadAsStringAsync());
            Expect((bool)answer["parts"]![0]!["visible"]! && !(bool)answer["parts"]![1]!["visible"]! &&
                answer["parts"]![1]!["paths"]!.AsArray().Count==0,"Occluded geometry appeared in view");
        }
        Console.WriteLine("OK visible outlines, occlusion, keyed requests and separate source tracings");

        // Synthetic signatures only. No photo fixture is stored or transmitted.
        foreach (string path in new[] { validate, translate+"?format=glb", translate+"?format=obj", preview, refine, review, snapshot, linesPath })
        {
            foreach (string mime in new[] { "image/jpeg", "image/png", "image/webp", "image/heic", "application/octet-stream", "multipart/form-data" })
                await Reject("not a photo",415,"unsupported_media_type","",path,mime);
            using var data = new ByteArrayContent(new byte[] { 255, 216, 255, 224, 0, 16, 74, 70, 73, 70 });
            data.Headers.ContentType = new("application/json");
            using var disguised = await client.PostAsync(path,data);
            Expect((int)disguised.StatusCode == 400, "Raw bytes accepted as JSON");
            var carrier = Json(path == refine || path == review ? sample : box);
            var recipe = path == refine || path == review ? carrier["model"]! : carrier;
            recipe["source"] = "data:image/png;base64,iVBORw0KGgo=";
            await Reject(carrier.ToJsonString(),422,"invalid_recipe",path == refine || path == review ? "/model/source" : "/source",path);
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
        await AgentTests.Run(client);
    }
}
