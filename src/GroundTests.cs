using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

static class GroundTests
{
    static void Check(bool condition,string reason)
    {
        if(!condition)throw new InvalidDataException(reason);
    }
    static void Near(double a,double b,double tolerance=.002) =>
        Check(double.IsFinite(a) && Math.Abs(a-b)<=tolerance,$"Expected {b} ± {tolerance}, got {a}");

    public static async Task Run(HttpClient http)
    {
        async Task<JsonNode> Post(string route,JsonNode body,int status=200,string? code=null)
        {
            using var req=new StringContent(body.ToJsonString(),Encoding.UTF8,"application/json");
            using var response=await http.PostAsync("/v1/"+route,req);
            var text=await response.Content.ReadAsStringAsync();
            Check((int)response.StatusCode==status,$"{route} expected {status}, got {response.StatusCode}: {text[..Math.Min(text.Length,260)]}");
            var doc=JsonNode.Parse(text)!;
            if(code!=null)Check((string?)doc["code"]==code,route+" wrong error "+text);
            return doc;
        }
        // A client AI can go straight from its local video analysis to one
        // completed proposal. Both shapes must work before any /frames call.
        foreach(var example in new[]{"video-building","terrain-correction"})
        {
            var submission=JsonNode.Parse(File.ReadAllText("examples/"+example+".json"))!;
            var comparison=await Post("review",submission);
            var change=comparison["edits"]![0]!;
            Check((bool)change["geometryChanged"]! && !(bool)comparison["autoMerge"]!,"Expected a reviewable geometry change");
            var candidate=await Post("refine",submission);
            var result=await Post("validate",candidate);
            if(example=="video-building")
            {
                Check((int)change["proposed"]!["sourceCount"]! == 1,"Frames in one clip must share provenance");
                Check((int)result["triangles"]! == 20 && (int)result["observations"]!["multiView"]! == 0,
                    "Expected 12 box triangles and the 8 submitted gable triangles");
            }
            else Near((double)change["shiftM"]!,2.5);
        }
        Console.WriteLine("OK direct client video-to-geometry proposals for buildings and ground without a media preflight");
        var video=JsonNode.Parse(File.ReadAllText("examples/video-frames.json"))!;
        var batch=await Post("frames",video);
        Check((int)batch["frameCount"]! == 2 && (int)batch["sourceCount"]! == 1,"Same clip counted twice");
        var frames=batch["captures"]!;
        var time=Timeline.Instant((string)frames[1]!["capturedAt"]!,"");
        Near((time-Timeline.Instant((string)frames[0]!["capturedAt"]!,"")).TotalMilliseconds,4250);
        Check((long)frames[0]!["video"]!["offsetMs"]! == 0,"Zero offset lost");
        var invalid=video.DeepClone();
        invalid["frames"]![1]!["offsetMs"]=0;
        await Post("frames",invalid,409,"time_conflict");
        invalid["frames"]![1]!["offsetMs"]=18000;
        await Post("frames",invalid,422);
        invalid=video.DeepClone();
        invalid["frames"]![0]!["features"]![0]!["rect"]![0]=2;
        await Post("frames",invalid,422);
        foreach(var field in new[]{"video","file","url","gps","rawExif","data"})
        {
            invalid=video.DeepClone();
            invalid[field]="excluded";
            await Post("frames",invalid,422);
        }
        foreach(var route in new[]{"frames","terrain","refine","review","validate","snapshot","translate?format=glb","preview","outlines","search","parts","geometry"})
        {
            using var media=new StringContent("probe",Encoding.UTF8,"video/mp4");
            using var result=await http.PostAsync("/v1/"+route,media);
            Check((int)result.StatusCode==415,"Video accepted on "+route);
        }
        var wall=JsonNode.Parse(File.ReadAllText("examples/building.json"))!;
        wall["captures"]=frames.DeepClone();
        var brick=wall["parts"]![0]!;
        brick["key"]="landing";
        brick["detail"]=2;
        brick["evidence"]=batch["confirmations"]![0]!["evidence"]!.DeepClone();
        var frameReport=await Post("validate",wall);
        Check((int)frameReport["observations"]!["multiView"]! == 0 && (int)frameReport["observations"]!["views"]! == 2,
            "Video frames incorrectly counted as independent sources");
        var atStart=await Post("snapshot?at=2025-04-10T01:00:00Z",wall);
        Check(atStart["parts"]![0]!["evidence"]!.AsArray().Count==1,"Future frame leaked into an earlier appearance");
        var proposal=JsonNode.Parse(File.ReadAllText("examples/terrain-correction.json"))!;
        proposal["captures"]=frames.DeepClone();
        proposal["corrections"]![0]!["evidence"]=batch["confirmations"]![0]!["evidence"]!.DeepClone();
        var before=proposal["model"]!;
        var review=await Post("review",proposal);
        var edit=review["edits"]![0]!;
        Near((double)edit["shiftM"]!,2.5);
        Check((int)edit["sourceCount"]! == 1 && (bool)review["reviewRequired"]! && !(bool)review["autoMerge"]!,"Ground review passed without human/agent gate");
        var after=await Post("refine",proposal);
        Check((int)after["version"]! == 2,"No revision increment");
        Check((long)after["captures"]![0]!["video"]!["offsetMs"]! == 0,"Frame offset lost on round trip");
        var validation=await Post("validate",after);
        Check((int)validation["ground"]!["modifiedVertices"]!>1,"Geometry unchanged");
        var query=new JsonObject{["model"]=after.DeepClone(),["points"]=JsonNode.Parse("[[0,0],[12,0],[20,20]]")};
        var ground=await Post("terrain",query);
        var sample=ground["samples"]![0]!;
        Near((double)sample["deltaM"]!,2.5);
        Near((double)sample["slope"]![0]!,.08,.004);
        Near((double)sample["slope"]![1]!,-.03,.004);
        Near((double)ground["samples"]![1]!["deltaM"]!,0);
        Near((double)ground["samples"]![2]!["deltaM"]!,0);
        var past=await Post("terrain?at=2025-04-10T01:00:02Z",query);
        Near((double)past["samples"]![0]!["deltaM"]!,0);
        var current=await Post("terrain?at=2025-04-10T01:00:04.250Z",query);
        Near((double)current["samples"]![0]!["deltaM"]!,2.5);
        var correctedHeight=(double)sample["elevationM"]!;
        var replacement=new JsonObject{
            ["modelId"]=after["id"]!.DeepClone(),["baseVersion"]=2,["model"]=after.DeepClone(),
            ["corrections"]=JsonNode.Parse("""
            [{"key":"survey","center":[0,0],"radiusM":12,"elevationM":0,"method":"survey","uncertaintyM":0.07,
              "observedAt":"2025-06-01T12:00:00Z","sourceUrl":"https://example.org/survey","replaces":"landing"}]
            """)
        };
        var newer=replacement["corrections"]![0]!;
        newer["elevationM"]=correctedHeight+1;
        var updated=await Post("refine",replacement);
        var rollback=await Post("snapshot?at=2025-05-01",updated);
        Check(JsonNode.DeepEquals(rollback["corrections"],after["corrections"]),"Earlier state changed");
        var final=await Post("terrain",new JsonObject{["model"]=updated});
        Near((double)final["anchorElevationM"]!,correctedHeight+1);
        Check((int)final["ground"]!["archivedControls"]! == 1,"Retired control still active");
        newer["observedAt"]="2025-03-01T08:00:00Z";
        await Post("refine",replacement,409,"time_conflict");
        newer.AsObject().Remove("replaces");
        await Post("review",replacement,409,"evidence_conflict");
        newer["elevationM"]=correctedHeight;
        await Post("review",replacement);
        var bad=after.DeepClone();
        bad["captures"]![1]!["capturedAt"]="2025-04-10T10:01:00+09:00";
        await Post("validate",bad,409,"time_conflict");
        foreach(var field in new[]{"uncertaintyM","radiusM","elevationM"})
        {
            bad=proposal.DeepClone();
            bad["corrections"]![0]![field]=0;
            await Post("refine",bad,422);
        }
        bad=proposal.DeepClone();
        bad["corrections"]![0]!["center"]![0]=45;
        await Post("refine",bad,422);
        bad=proposal.DeepClone();
        bad["baseVersion"]=0;
        await Post("refine",bad,409,"revision_conflict");
        bad=after.DeepClone();
        bad["corrections"]![0]!["evidence"]![0]!["view"]="v123";
        await Post("validate",bad,422);
        var free=await Post("terrain",JsonNode.Parse("""{"lat":29.5552,"lon":106.5698,"km":0.1}""")!);
        var seed=free["model"]!;
        await Post("validate",seed);
        var building=await Post("terrain",JsonNode.Parse("""{"modelId":"cn-cq-shibati-lantern-court","baseVersion":3}""")!);
        Near((double)free["anchorElevationM"]!,(double)building["anchorElevationM"]!);
        var road=await Post("terrain",new JsonObject{["model"]=JsonNode.Parse(File.ReadAllText("examples/road.json"))});
        Check(road["model"]!=null,"Road location cannot query shared ground");
        var district=await Post("terrain",JsonNode.Parse("""{"modelId":"halla-terrain","baseVersion":1}""")!);
        Check((double)district["anchorElevationM"]! > 1400,"Existing terrain regression");
        Check(JsonNode.DeepEquals(await Post("validate",before),await Post("validate",before)),"Non-deterministic base");

        // Assert the same control reaches the actual exported mesh, not only summaries.
        using var body=new StringContent(after.ToJsonString(),Encoding.UTF8,"application/json");
        using var model=await http.PostAsync("/v1/translate?format=glb",body);
        var bytes=await model.Content.ReadAsByteArrayAsync();
        var length=BitConverter.ToInt32(bytes,12);
        var gltf=JsonNode.Parse(Encoding.UTF8.GetString(bytes,20,length))!;
        int hits=0;
        for(int i=0;i<(int)gltf["accessors"]![0]!["count"]!;i++)
        {
            int b=28+length+12*i;
            if(BitConverter.ToSingle(bytes,b)==0 && BitConverter.ToSingle(bytes,b+8)==0)
            {
                Near(BitConverter.ToSingle(bytes,b+4),correctedHeight);
                hits++;
            }
        }
        Check(hits==1,"Missing control-centre vertex");
        using var obj=await http.PostAsync("/v1/translate?format=obj",body);
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        var line=(await obj.Content.ReadAsStringAsync()).Split('\n').Where(l=>l.StartsWith("v "))
            .Select(l=>l.Split(' ')).Single(v=>float.Parse(v[1],culture)==0 && float.Parse(v[3],culture)==0);
        Near(double.Parse(line[2],culture),correctedHeight);
        // Registration in one patch must affect a different overlapping patch,
        // including across the longitude seam, without mutating either recipe.
        var draft=Recipe.Parse(JsonSerializer.SerializeToElement(after));
        var layer=draft with{Lon=179.99998,Lat=28.0};
        var atlas=new GroundCatalog([layer]);
        Relief.offset(layer.Lat.Value,layer.Lon.Value,8,3,out double lat,out double lon);
        var neighbour=layer with {Id="other",Lat=lat,Lon=lon,Corrections=null,Captures=null};
        var local=Relief.Local(lat,lon,layer.Lat.Value,layer.Lon.Value)!.Value;
        Near(local.East,-8);
        Near(local.North,-3);
        var shared=Mesh.Field(neighbour,atlas);
        var baseline=Mesh.Field(neighbour,new GroundCatalog([]));
        Near(shared.Height(local.East,local.North)-baseline.Height(local.East,local.North),2.5,.01);
        var alternate=neighbour with {Grid=null};
        var combined=Mesh.Field(alternate,atlas);
        Near(combined.Height(local.East,local.North),Mesh.Field(layer,atlas).Height(0,0),.01);
        var earlier=Mesh.Field(Ground.AsOf(neighbour,"2024-01-01"),atlas);
        Near(earlier.Height(0,0),baseline.Height(0,0));
        Near(Mesh.Field(layer,atlas).Height(0,0),Mesh.Field(layer,new GroundCatalog([])).Height(0,0));
        Console.WriteLine("OK video timing and sources, local ground, replacement, shared patches, GLB and OBJ");
    }
}
