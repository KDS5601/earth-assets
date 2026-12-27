using System.Text.Json;
using System.Text.Json.Nodes;

// Convert this study's original parametric lamp bodies into analytic primitives.
// Disconnected smooth ellipsoids in this particular source have 16 by 10 sections.
if (args.Length != 2) throw new ArgumentException("Supply the Shibati v1 JSON path and a new output path.");
var scene = JsonNode.Parse(File.ReadAllBytes(args[0]))!.AsObject();
if ((string?)scene["id"] != "cn-cq-shibati-lantern-court" || (int)scene["version"]! != 1) throw new InvalidDataException();
int edited = 0, finished = 0;
foreach (var p in scene["parts"]!.AsArray())
{
    var key = (string)p!["key"]!;
    var material = key.Split('-').Last();
    string? finish = material switch {
        "brick" or "bricklight" => "brick",
        "beam" or "wood" or "oak" or "umber" or "honey" => "timber",
        "stone" or "stonelight" or "basalt" or "step" or "ridge" or "rock" => "stone",
        _ when material.StartsWith("rock") || material.StartsWith("slab") || material.StartsWith("tile") => "stone",
        _ => null
    };
    if (finish != null) { p["finish"] = finish; finished++; }
    if (!key.StartsWith("23-lanterns-") || material != "scarlet") continue;
    var data = p["surface"]!["vertices"]!.AsArray();
    var indices = p["surface"]!["indices"]!.AsArray();
    const int count = 146;
    if (data.Count != 12*count*3 || indices.Count != 12*288*3) throw new InvalidDataException(key);
    var bodies = new JsonArray();
    for (int n = 0; n < 12; n++)
    {
        if (indices.Skip(n*864).Take(864).Any(index => (int)index! / count != n)) throw new InvalidDataException(key);
        var values = new double[6];
        for (int k=0; k<3; k++)
        {
            var axis = Enumerable.Range(0,count).Select(i => (double)data[(n*count+i)*3+k]!).ToArray();
            values[k] = Math.Round((axis.Min()+axis.Max())/2,7);
            values[k+3] = Math.Round((axis.Max()-axis.Min())/2,7);
        }
        for (int i=0; i<count; i++)
        {
            double dist = Enumerable.Range(0,3).Sum(k => Math.Pow(((double)data[3*(n*count+i)+k]! - values[k])/values[k+3],2));
            if (Math.Abs(dist-1) > .00005) throw new InvalidDataException("Not an ellipsoid");
        }
        bodies.Add(JsonSerializer.SerializeToNode(values));
        edited++;
    }
    p.AsObject().Remove("surface");
    p["ellipsoids"] = bodies;
}
if (edited != 120) throw new InvalidDataException("Expected 120 lamps.");
scene["version"] = 3;
// Public precision is one calendar day. Never infer a time zone from location.
scene["captures"] = JsonNode.Parse("""
[
  {
    "view": "v1",
    "imageSize": [
      6120,
      8160
    ],
    "timeSource": "exif",
    "sequence": 2,
    "focalLength35mm": 23,
    "capturedOn": "2026-09-19"
  },
  {
    "view": "v2",
    "imageSize": [
      6120,
      8160
    ],
    "timeSource": "exif",
    "sequence": 3,
    "focalLength35mm": 13,
    "capturedOn": "2026-09-19"
  },
  {
    "view": "v3",
    "imageSize": [
      6120,
      8160
    ],
    "timeSource": "exif",
    "sequence": 1,
    "focalLength35mm": 23,
    "capturedOn": "2026-09-19"
  }
]
""");
scene["source"] = (string)scene["source"]! + " Rounded lanterns re-expressed from the v1 geometry. Brick, wood and stone patterns are procedural estimates. No new photography or measurements.";
using var output = new StreamWriter(new FileStream(args[1], FileMode.CreateNew, FileAccess.Write)) { NewLine = "\n" };
var parts = scene["parts"]!.AsArray();
scene.Remove("parts");
var opts = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
output.WriteLine(scene.ToJsonString(opts)[..^1]+",\"parts\":[");
for(int i=0; i<parts.Count; i++)
    output.WriteLine(parts[i]!.ToJsonString(opts)+(i+1<parts.Count ? "," : ""));
output.WriteLine("]}");
Console.WriteLine($"Upgraded {edited} lantern bodies, assigned {finished} finishes.");
