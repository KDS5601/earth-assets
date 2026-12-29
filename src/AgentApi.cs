using System.Text.Json;

record ModelReference(string ModelId,int BaseVersion);
record ModelSearch(string? Text=null,string? Kind=null,double? Lat=null,double? Lon=null,
    double? RadiusM=null,int Offset=0,int Limit=20);
record PartQuery(string ModelId,int BaseVersion,string? Basis=null,string? Part=null,int Offset=0,int Limit=20);
record GeometryQuery(string ModelId,int BaseVersion,string Part,int Offset=0,int Limit=128);

static class AgentApi
{
    public static object Capabilities() => new {
        version="1.6.1", openapi="/translate.openapi.json", schema="/model.schema.json",
        preview=new {defaultResolution="full", defaultView="auto", views=new[]{"auto","oblique","front"},
            autoView=new {shared="front",other="oblique",compact="oblique"},
            full=new PreviewOptions().Dimensions, compact=new PreviewOptions(Compact:true).Dimensions},
        transports=new[]{"http-loopback","mcp-stdio"}, input="application/json",
        limits=new {modelBytes=Translation.BodyLimit,proposalBytes=Translation.RefineLimit(Translation.BodyLimit),
            listPage=100,geometryPage=1024,depth=32,frameBatch=1024,terrainSamples=256,activeControls=Ground.MaxActive},
        policy=new {acceptsPhotos=false,acceptsVideos=false,acceptsRawExif=false,executesContributions=false,
            originalImages="client_only",preview="human_explorer",publishes=false,autoMerge=false,mergeRole="maintainer_ai"},
        media=new {interpreter="contributor_ai",location="client_device",filesAccepted=false,pixelsAccepted=false,
            requestSchema="#/components/schemas/Refinement",submit="/v1/review",original="keep_local",
            payload=new[]{"modelId","baseVersion","captures","corrections_or_keyed_geometry"},
            optionalMetadataCheck="/v1/frames",requiresPreflight=false},
        reference=new {modelId="cn-cq-shibati-lantern-court",baseVersion=3},
        contribution=new {
            route="website",whenGitUnavailable="anonymous_https",askForGitSetup=false,askForRoute=false,
            requiresContributionRequest=true,sendOriginals=false,
            publicPlacePhotos="presume_permission_for_derived_geometry",
            askAboutRights="only_with_strong_contrary_evidence",
            photoReview=new {before="inventory_visible_regions",compare="render_on_device",onGaps="refine_then_validate_again",uploadsPhotos=false},
            guide="https://kds5601.github.io/earth/guide.html#contribute",
            overview="https://earth-contributions.vivaciousaccordion32.chatgpt.site/v1/overview",overviewTool="earth_overview",
            widePhoto="trace_on_device_then_simplify",overviewWrites=false,
            cameraMetadata="transient",positionHint="nearby_candidates",storeCameraPosition=false,
            contract="https://earth-contributions.vivaciousaccordion32.chatgpt.site/openapi.json",
            terrain="https://earth-contributions.vivaciousaccordion32.chatgpt.site/v1/terrain",
            validate="https://earth-contributions.vivaciousaccordion32.chatgpt.site/v1/submissions?validateOnly=true",
            submit="https://earth-contributions.vivaciousaccordion32.chatgpt.site/v1/submissions",
            method="POST",receiptStatus=202
        },
        workflows=new {
            align=new[]{"parts","review","inspect_alignment_and_conflicts","refine","validate"},
            widePhoto=new[]{"trace_on_device","website_overview","match_catalog"},
            inspect=new[]{"search","parts","geometry","outlines"},
            contribute=new[]{"search","parts","review","refine","validate","website_validate","website_submit"},
            video=new[]{"review","refine","validate","website_validate","website_submit"},
            terrain=new[]{"terrain","review","refine","terrain","translate","website_validate","website_submit"},
            compare=new[]{"snapshot","outlines","review"}, export=new[]{"validate","translate","preview"},
            maintainer=new[]{"check_revision","review","verify_provenance","check_ci","decide_on_request"}
        },
        actions=new[]{"search","parts","geometry","frames","terrain","validate","outlines","snapshot","review","refine","translate","preview"}
            .Select(id=>new {id,method="POST",path="/v1/"+id,mcp="earth_"+id})
    };

    public static string Recovery(string code) => code switch {
        "revision_conflict" or "not_found" => "refresh_catalog",
        "detail_loss" or "time_conflict" or "evidence_conflict" => "resolve_evidence",
        "no_new_evidence" => "skip_duplicate",
        "alignment_conflict" => "inspect_alignment_and_split",
        "no_observations" => "check_capture_dates",
        "unknown_part" or "duplicate_part" => "refresh_parts",
        "payload_too_large" => "split_request",
        "unsupported_media_type" => "send_json_only",
        _ => "correct_field"
    };

    public static T Read<T>(JsonElement root)
    {
        if(root.ValueKind!=JsonValueKind.Object) throw new RecipeError("invalid_recipe","","Expected a JSON object.");
        Recipe.NoNulls(root,"");
        try{return root.Deserialize<T>(Recipe.Options)!;}
        catch(JsonException e)
        {
            throw new RecipeError("invalid_recipe",(e.Path??"$").TrimStart('$').Replace('.','/'),"Invalid query field or type.");
        }
    }

    public static Recipe Resolve(IReadOnlyDictionary<string,Recipe> catalog,string id,int version)
    {
        if(!Refinement.IsKey(id)||!catalog.TryGetValue(id,out var model))
            throw new RecipeError("not_found","/modelId","Use a registered model ID.");
        if(version!=model.Version)throw new RecipeError("revision_conflict","/baseVersion","Reload the registered version.");
        return model;
    }

    static void Page(int offset,int limit,int max=100)
    {
        if(offset<0)throw new RecipeError("invalid_recipe","/offset","Use a zero-based offset.");
        if(limit<1||limit>max)throw new RecipeError("invalid_recipe","/limit",$"Limit must be between 1 and {max}.");
    }
    static int? Next(int start,int limit,int total) => (long)start+limit<total ? start+limit : null;
    static double Distance(double y,double x,double lat,double lon)
    {
        const double rad=Math.PI/180;
        double a=Math.Pow(Math.Sin((y-lat)*rad/2),2)+Math.Cos(lat*rad)*Math.Cos(y*rad)*Math.Pow(Math.Sin((x-lon)*rad/2),2);
        return 12742017.6*Math.Asin(Math.Sqrt(Math.Clamp(a,0,1)));
    }
    public static object Search(IReadOnlyDictionary<string,Recipe> catalog,ModelSearch q)
    {
        Page(q.Offset,q.Limit);
        if(q.Text?.Length>128)throw new RecipeError("invalid_recipe","/text","Use up to 128 characters.");
        if(q.Kind is not (null or "building" or "terrain" or "planet" or "road"))
            throw new RecipeError("invalid_kind","/kind","Unknown kind.");
        if(q.Lat!=null||q.Lon!=null||q.RadiusM!=null)
        {
            if(q.Lat is not (>=-90 and <=90))throw new RecipeError("invalid_recipe","/lat","Use a target latitude.");
            if(q.Lon is not (>=-180 and <=180))throw new RecipeError("invalid_recipe","/lon","Use a target longitude.");
            if(q.RadiusM is not (>0 and <=21000000))throw new RecipeError("invalid_recipe","/radiusM","Provide a search radius.");
        }
        var result=catalog.Values.Where(m=>(q.Kind==null||m.Kind==q.Kind) && (q.Text==null||
            (m.Id+" "+m.Title+" "+m.Title_en).Contains(q.Text,StringComparison.OrdinalIgnoreCase)))
            .Select(m=>new{modelId=m.Id,baseVersion=m.Version,m.Kind,m.Title,m.Title_en,m.Lat,m.Lon,m.Unit,
                partCount=m.Parts?.Length,viewCount=m.Captures?.Length,
                controlCount=m.Kind=="terrain"?(int?)Ground.Active(m).Length:null,
                distanceM=q.Lat.HasValue && m.Lat.HasValue ? (double?)Math.Round(Distance(q.Lat.Value,q.Lon!.Value,m.Lat.Value,m.Lon!.Value),2) : null})
            .Where(m=>q.RadiusM==null || m.distanceM<=q.RadiusM)
            .OrderBy(m=>m.distanceM).ThenBy(m=>m.modelId,StringComparer.Ordinal).ToArray();
        return new{total=result.Length,offset=q.Offset,nextOffset=Next(q.Offset,q.Limit,result.Length),
            items=result.Skip(q.Offset).Take(q.Limit)};
    }

    public static string Basis(Part p,int sources) => p.Detail==0?"inferred":p.Detail==1?"observed-outline":sources>1?"multiple-views":"single-view";
    static string Shape(Part p)=>p.Surface!=null?"surface":p.Ellipsoids!=null?"ellipsoids":"box";
    static int Rows(Part p)=>p.Surface is { } s ? Math.Max(s.Vertices.Length,s.Indices.Length)/3 : p.Ellipsoids?.Length??1;
    static Part[] PartsOf(Recipe r) => r.Parts??throw new RecipeError("invalid_kind","/modelId","Building required.");
    public static object Parts(Recipe r,PartQuery q)
    {
        Page(q.Offset,q.Limit);
        if(q.Basis is not(null or "inferred" or "observed-outline" or "single-view" or "multiple-views"))
            throw new RecipeError("invalid_recipe","/basis","Unknown observation category.");
        var parts=PartsOf(r);
        var count=r.SourceCounter();
        if(q.Part!=null && !parts.Any(p=>p.Key==q.Part))throw new RecipeError("unknown_part","/part","Unknown part.");
        var subset=parts.Where(p=>(q.Part==null||q.Part==p.Key)&&(q.Basis==null||Basis(p,count(p))==q.Basis)).ToArray();
        return new{modelId=r.Id,baseVersion=r.Version,total=subset.Length,offset=q.Offset,nextOffset=Next(q.Offset,q.Limit,subset.Length),
            items=subset.Skip(q.Offset).Take(q.Limit).Select(p=>new{
                part=p.Key,shape=Shape(p),basis=Basis(p,count(p)),detail=p.Detail,views=p.Evidence?.Select(x=>x.View).ToArray()??[],
                triangles=Mesh.TrianglesFor(p),rows=Rows(p),p.Color,p.Finish,
                priorStates=r.History?.Count(e=>e.Part.Key==p.Key)??0
            })};
    }

    public static object Geometry(Recipe r,GeometryQuery q)
    {
        Page(q.Offset,q.Limit,1024);
        var part=PartsOf(r).SingleOrDefault(p=>p.Key==q.Part)??throw new RecipeError("unknown_part","/part","Unknown part.");
        var tokens=(part.Evidence??[]).Select(o=>o.View).ToHashSet();
        int total=Rows(part);
        if(q.Offset>=total)throw new RecipeError("invalid_recipe","/offset","Offset exceeds available geometry.");
        T[] Slice<T>(T[] a) => a.AsSpan(Math.Min(q.Offset*3,a.Length),Math.Max(0,Math.Min(q.Limit*3,a.Length-q.Offset*3))).ToArray();
        return new{modelId=r.Id,baseVersion=r.Version,part=part.Key,shape=Shape(part),basis=Basis(part,r.SourceCounter()(part)),
            unit=r.Unit,frame="east-north-up",r.Lat,r.Lon,part.Center,part.Yaw,part.Size,part.Color,part.Finish,
            offset=q.Offset,total,nextOffset=Next(q.Offset,q.Limit,total),
            vertexCount=part.Surface?.Vertices.Length/3,triangleCount=Mesh.TrianglesFor(part),
            vertices=part.Surface==null?null:Slice(part.Surface.Vertices),
            indices=part.Surface==null?null:Slice(part.Surface.Indices),
            ellipsoids=part.Ellipsoids?.Skip(q.Offset).Take(q.Limit),
            observations=q.Offset==0?part.Evidence:null,
            captures=q.Offset==0?r.Captures?.Where(c=>tokens.Contains(c.View)):null};
    }
}
