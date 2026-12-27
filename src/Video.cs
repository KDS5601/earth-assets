using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

// These are presentation timestamps chosen by the contributor AI on its own
// device. No decoder, upload, URL fetch or inference runs on this service.
record VideoFrame(string Clip,[property:JsonIgnore(Condition=JsonIgnoreCondition.Never)] long OffsetMs);
record FrameFeature(string Key,double[] Rect,double[][]? Outline=null);
record FrameInput(string View,long OffsetMs,FrameFeature[]? Features=null,double? AzimuthDeg=null,double? FocalLength35mm=null);
record ClipInput(string Clip,int[] ImageSize,string TimeSource,string StartedAt,FrameInput[] Frames,
    long? DurationMs=null,double? FocalLength35mm=null);

static class Video
{
    const long MaxMs=604800000;
    static void Require(bool ok,string path,string detail,string code="invalid_recipe")
    {
        if(!ok)throw new RecipeError(code,path,detail);
    }
    static bool Valid(string clip) => clip!=null && Regex.IsMatch(clip,@"\Ac[1-9][0-9]{0,7}\z");

    public static void Check(Capture c,string path)
    {
        if(c.Video==null)return;
        Require(Valid(c.Video.Clip),path+"/video/clip","Use an anonymous clip token such as c1.");
        Require(c.Video.OffsetMs is >=0 and <=MaxMs,path+"/video/offsetMs","Use a non-negative presentation offset in milliseconds, up to seven days.");
    }

    public static void CheckClips(IEnumerable<Capture> all)
    {
        var seen=new HashSet<(string,long)>();
        var clocks=new Dictionary<string,long>();
        var metadata=new Dictionary<string,Capture>();
        int index=0;
        foreach(var c in all)
        {
            string path=$"/captures/{index++}/video";
            if(c.Video is not { } frame)continue;
            Require(seen.Add((frame.Clip,frame.OffsetMs)),path,"This frame is already registered.","evidence_conflict");
            if(!metadata.TryAdd(frame.Clip,c))
            {
                var first=metadata[frame.Clip];
                Require(first.ImageSize.SequenceEqual(c.ImageSize) && first.TimeSource==c.TimeSource &&
                    (first.CapturedAt==null)==(c.CapturedAt==null),path,"Inconsistent clip metadata.","evidence_conflict");
            }
            if(c.CapturedAt==null)continue;
            long ticks=Timeline.Instant(c.CapturedAt,path).UtcTicks-frame.OffsetMs*TimeSpan.TicksPerMillisecond;
            Require(ticks>=0 && (clocks.TryAdd(frame.Clip,ticks)||clocks[frame.Clip]==ticks),path,"Frame times imply different clip start times.","time_conflict");
        }
    }

    public static string Source(Observation o,IReadOnlyDictionary<string,Capture> views) =>
        views.TryGetValue(o.View,out var capture) && capture.Video!=null ? capture.Video.Clip : o.View;

    public static object Normalize(JsonElement input)
    {
        var clip=AgentApi.Read<ClipInput>(input);
        Require(Valid(clip.Clip),"/clip","Use an anonymous clip token such as c1.");
        var start=Timeline.Instant(clip.StartedAt,"/startedAt");
        Require(clip.FocalLength35mm is null or >0 and <=10000,"/focalLength35mm","Invalid 35 mm equivalent.");
        Require(clip.DurationMs is null or >0 and <=MaxMs,"/durationMs","Use the clip duration in milliseconds.");
        Require(clip.Frames.Length is >=1 and <=1024,"/frames","Send 1–1024 selected frames.");
        var views=new HashSet<string>();
        var captures=new List<Capture>();
        var grouped=new Dictionary<string,List<Observation>>();
        long previous=-1;
        int index=0;
        foreach(var raw in input.GetProperty("frames").EnumerateArray())
        {
            var path=$"/frames/{index}";
            var frame=clip.Frames[index++];
            Require(frame!=null && raw.ValueKind==JsonValueKind.Object,path,"Expected frame metadata.");
            Recipe.NoNulls(raw,path);
            Require(views.Add(frame!.View),path+"/view","Duplicate view.","evidence_conflict");
            Require(frame.OffsetMs>=0 && frame.OffsetMs<=MaxMs && (!clip.DurationMs.HasValue || frame.OffsetMs<clip.DurationMs),path+"/offsetMs","Offset outside the clip.");
            Require(frame.OffsetMs>previous,path+"/offsetMs","Send distinct presentation offsets in chronological order.","time_conflict");
            previous=frame.OffsetMs;
            DateTimeOffset instant;
            try{instant=start.AddMilliseconds(frame.OffsetMs);}
            catch(ArgumentOutOfRangeException){throw new RecipeError("invalid_recipe",path+"/offsetMs","Frame time overflows the calendar.");}
            var c=new Capture(frame.View,clip.ImageSize,clip.TimeSource,CapturedAt:instant.ToString("O",CultureInfo.InvariantCulture),
                FocalLength35mm:frame.FocalLength35mm??clip.FocalLength35mm,AzimuthDeg:frame.AzimuthDeg,
                Video:new VideoFrame(clip.Clip,frame.OffsetMs));
            Timeline.CheckCapture(c,path);
            captures.Add(c);
            if(frame.Features==null)continue;
            Require(frame.Features.Length is >0 and <=256,path+"/features","Supply 1–256 visible features.");
            var keys=new HashSet<string>();
            int j=0;
            foreach(var item in raw.GetProperty("features").EnumerateArray())
            {
                string where=path+"/features/"+j;
                var feature=frame.Features[j++];
                Require(feature!=null && Refinement.IsKey(feature.Key) && keys.Add(feature.Key),where+"/key","Supply one entry per visible key per frame.");
                Recipe.NoNulls(item,where);
                var region=new Observation(frame.View,feature!.Rect,null,feature.Outline);
                Refinement.CheckEvidence(new Part([0,0,0],Key:feature.Key,Detail:1,Evidence:[region]),where);
                if(!grouped.TryGetValue(feature.Key,out var list))grouped[feature.Key]=list=[];
                Require(list.Count<128,where,"Select up to 128 observations per part.");
                list.Add(region);
            }
        }
        return new {clip=clip.Clip,frameCount=captures.Count,sourceCount=1,captures,
            confirmations=grouped.Count==0?null:grouped.Select(pair=>new Confirmation(pair.Key,pair.Value.ToArray())).ToArray()};
    }
}
