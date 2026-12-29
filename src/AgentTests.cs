using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

static class AgentTests
{
    static void Check(bool condition,string name)
    {
        if (!condition) throw new Exception("Agent contract failed: "+name);
    }

    public static async Task Run(HttpClient http)
    {
        var discovery=JsonNode.Parse(await http.GetStringAsync("/v1/capabilities"))!;
        Check((bool)discovery["policy"]!["acceptsPhotos"]! == false,"no image payloads");
        Check((bool)discovery["policy"]!["autoMerge"]! == false,"no auto-merge");
        var intake=discovery["contribution"]!;
        Check((string?)intake["cameraMetadata"]=="transient" && !(bool)intake["storeCameraPosition"]!, "transient camera metadata");
        Check((string?)intake["overview"]=="https://earth-contributions.vivaciousaccordion32.chatgpt.site/v1/overview" &&
            (string?)intake["overviewTool"]=="earth_overview" && !(bool)intake["overviewWrites"]!, "read-only wide photo");
        Check((string?)intake["route"]=="website" && (string?)intake["whenGitUnavailable"]=="anonymous_https"
            && !(bool)intake["askForGitSetup"]! && !(bool)intake["askForRoute"]!, "direct website intake");
        Check((bool)intake["requiresContributionRequest"]! && !(bool)intake["sendOriginals"]!
            && (string?)intake["publicPlacePhotos"]=="presume_permission_for_derived_geometry"
            && (string?)intake["askAboutRights"]=="only_with_strong_contrary_evidence","public photo policy");
        const string submitUrl="https://earth-contributions.vivaciousaccordion32.chatgpt.site/v1/submissions";
        Check((string?)intake["validate"]==submitUrl+"?validateOnly=true" && (string?)intake["submit"]==submitUrl,
            "validate and submit to the same anonymous service");
        foreach(var (key,value) in discovery["workflows"]!.AsObject())
        {
            var workflow=value!.AsArray().Select(x=>(string?)x).ToArray();
            bool posts=key is "contribute" or "video" or "terrain" or "calibrate";
            Check(!workflow.Contains("git_pr") && (posts
                ? workflow.TakeLast(2).SequenceEqual(new[]{"website_validate","website_submit"})
                : !workflow.Contains("website_submit")), "website intake is restricted to contribution workflows");
        }
        var spec=JsonNode.Parse(await http.GetStringAsync("/translate.openapi.json"))!;
        Check((string?)spec["info"]!["version"]==(string?)discovery["version"],"discovery version");
        var preview=discovery["preview"]!;
        Check((string?)preview["defaultResolution"]=="full" && (string?)preview["defaultView"]=="auto"
            && (int)preview["full"]!["width"]! == 4000 && (int)preview["full"]!["height"]! == 2800
            && (int)preview["compact"]!["width"]! == 1280 && (int)preview["compact"]!["height"]! == 896,"preview defaults");
        foreach(var op in discovery["actions"]!.AsArray())
            Check(spec["paths"]![(string)op!["path"]!]!["post"]!=null,"documented route");
        async Task<JsonNode> Post(string route,string data,int status=200)
        {
            using var body=new StringContent(data,Encoding.UTF8,"application/json");
            using var reply=await http.PostAsync("/v1/"+route,body);
            var json=JsonNode.Parse(await reply.Content.ReadAsStringAsync())!;
            Check((int)reply.StatusCode==status,route+" status "+reply.StatusCode);
            return json;
        }
        const string offsetCase="""
        {"modelId":"two-views","baseVersion":1,"model":{"id":"two-views","kind":"building","scope":"exterior",
          "title":"Test","version":1,"unit":"m","lat":37,"lon":126,"source":"Synthetic",
          "sourceUrl":"https://example.org/test","license":"Synthetic","parts":[
          {"key":"pier","center":[0,0,1],"size":[2,1,2],"detail":1,"evidence":[{"view":"v1","rect":[0,0,1,1]}]}]},
          "additions":[{"key":"alias","center":[0.2,0,1],"size":[2,1,2],"detail":1,"evidence":[{"view":"v2","rect":[0,0,1,1]}]}]}
        """;
        var alignment=(await Post("review",offsetCase))["alignment"]!;
        Check((string?)alignment["status"]=="review_required" &&
            (string?)alignment["conflicts"]![0]!["existing"]=="pier","report displaced alias");
        Check((string?)(await Post("refine",offsetCase,409))["code"]=="alignment_conflict","hold displaced alias");
        var results=await Post("search","""{"lat":29.55,"lon":106.57,"radiusM":2000,"kind":"building","text":"Shibati"}""");
        Check((int)results["total"]! == 1,"search radius");
        var entry=results["items"]![0]!;
        var target=new JsonObject {["modelId"]=entry["modelId"]!.DeepClone(),["baseVersion"]=entry["baseVersion"]!.DeepClone()};
        string Id(string suffix) => target.ToJsonString()[..^1]+","+suffix+"}";
        var parts=await Post("parts",Id("\"basis\":\"inferred\",\"limit\":2"));
        Check((int)parts["nextOffset"]! == 2 && parts["items"]!.AsArray().Count == 2,"compact parts");
        var geometry=await Post("geometry",Id("\"part\":\"22-marquee-ink\",\"limit\":2"));
        Check((int)geometry["nextOffset"]! == 2 && geometry["vertices"]!.AsArray().Count==6,"geometry page");
        var reference=target.ToJsonString();
        var first=await Post("validate",reference);
        var candidate=Id("""
            "captures":[{"view":"v90001","imageSize":[640,480],"timeSource":"manual","capturedOn":"2026-11-01"}],
            "confirmations":[{"key":"22-marquee-ink","evidence":[{"view":"v90001","rect":[0.1,0.1,0.4,0.7]}]}]
            """);
        var review=await Post("review",candidate);
        Check(!(bool)review["autoMerge"]! && (bool)review["reviewRequired"]! &&
            !(bool)review["edits"]![0]!["geometryChanged"]!,"metadata-only review");
        Check(JsonNode.DeepEquals(first,await Post("validate",reference)),"immutable catalog");
        target["baseVersion"]=int.MaxValue;
        var stale=await Post("parts",target.ToJsonString(),409);
        Check((string?)stale["action"]=="refresh_catalog","version conflict recovery");
        target["baseVersion"]=entry["baseVersion"]!.DeepClone();
        foreach(var route in new[]{"search","parts","geometry"}) {
            using var bad=new StringContent("probe",Encoding.UTF8,"image/jpeg");
            using var reply=await http.PostAsync("/v1/"+route,bad);
            Check((int)reply.StatusCode==415,"photo rejection");
        }
        await Post("search","""{"photo":"disallowed"}""",422);
        await Post("search","""{"lon":30}""",422);
        await Post("geometry",Id("\"part\":\"a\",\"limit\":1025"),422);
        Console.WriteLine("OK AI discovery, catalog references, paging, no image uploads and read-only review");
        await GroundTests.Run(http);
        await Stdio();
    }

    static async Task Stdio()
    {
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var start=new ProcessStartInfo("dotnet") {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true};
        start.ArgumentList.Add(typeof(AgentMcp).Assembly.Location);
        start.ArgumentList.Add("mcp");
        using var process=Process.Start(start) ?? throw new InvalidOperationException("MCP failed to launch");
        using var input=process.StandardInput;
        async Task<JsonNode> Request(string data)
        {
            await input.WriteLineAsync(data);
            var message=JsonNode.Parse(await process.StandardOutput.ReadLineAsync(cts.Token)??"{}")!;
            Check((string?)message["jsonrpc"]=="2.0" && message["error"]==null,"stdio envelope");
            return message["result"]!;
        }
        try
        {
            var init=await Request("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"earth-ci","version":"1"}}}""");
            Check(init["capabilities"]!["tools"]!=null,"MCP tools");
            await input.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            var list=await Request("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            Check(list["tools"]!.AsArray().Any(t=>(string?)t!["name"]=="earth_review"),"review tool");
            var found=await Request("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"earth_search","arguments":{"text":"Shibati"}}}""");
            Check((int)found["structuredContent"]!["total"]! == 1,"MCP search");
            var denied=await Request("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"earth_search","arguments":{"photo":"blocked"}}}""");
            Check((bool)denied["isError"]!,"MCP input policy");
            var frames=await Request("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"earth_frames","arguments":{"body":{"clip":"c7","startedAt":"2025-02-01T00:00:00Z","imageSize":[100,100],"timeSource":"manual","frames":[{"view":"v1","offsetMs":0}]}}}}""");
            Check((int)frames["structuredContent"]!["frameCount"]! == 1,"MCP video frames");
            var ground=await Request("""{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"earth_terrain","arguments":{"body":{"lat":35,"lon":120,"km":0.1}}}}""");
            Check((string?)ground["structuredContent"]!["model"]!["kind"]=="terrain","MCP ground seed");
            var demo=JsonNode.Parse(File.ReadAllText("examples/building.json"))!;
            var render=await Request(System.Text.Json.JsonSerializer.Serialize(new {
                jsonrpc="2.0",id=7,method="tools/call",@params=new {
                    name="earth_preview",arguments=new {body=demo,resolution="compact",view="front"}
                }
            }));
            var image=render["structuredContent"]!;
            Check((string?)image["contentType"]=="image/png","MCP preview");
            var token=image["token"]!.GetValue<string>();
            var chunk=await Request(System.Text.Json.JsonSerializer.Serialize(new {
                jsonrpc="2.0",id=8,method="tools/call",@params=new {name="earth_chunk",arguments=new {token,offset=0}}
            }));
            var png=Convert.FromBase64String((string)chunk["structuredContent"]!["base64"]!);
            Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16))==1280,"MCP compact preview");
            var invalid=await Request(System.Text.Json.JsonSerializer.Serialize(new {
                jsonrpc="2.0",id=9,method="tools/call",@params=new {
                    name="earth_outlines",arguments=new {body=demo,view="no-such-view"}
                }
            }));
            Check((bool)invalid["isError"]! && (string?)invalid["structuredContent"]!["pointer"]=="/view","MCP view validation");
            input.Close();
            await process.WaitForExitAsync(cts.Token);
            Check(process.ExitCode==0,"clean EOF");
            Console.WriteLine("OK stdio MCP initialize, list, call, photo rejection and shutdown");
        }
        finally { if(!process.HasExited)process.Kill(); }
    }
}
