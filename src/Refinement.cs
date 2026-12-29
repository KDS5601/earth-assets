using System.Text.Json;
using System.Text.RegularExpressions;

// A view token is an opaque reference assigned by the author. Pixels, filenames,
// raw EXIF, private camera positions and identifiers are excluded.
static class Refinement
{
    public static bool IsKey(string? key) => key is not null && Regex.IsMatch(key, @"\A[a-z0-9][a-z0-9-]{0,63}\z");
    static void Require(bool pass, string path, string hint, string code = "invalid_recipe")
    {
        if (!pass) throw new RecipeError(code, path, hint);
    }

    public static void CheckEvidence(Part p, string path)
    {
        Require(p.Detail is >= 0 and <= 2, path + "/detail", "Use 0 for inferred, 1 for visible outline or 2 for detailed visible features.");
        if (p.Detail == 0 && p.Evidence is null) return;
        Require(p.Key != null, path + "/key", "Use a stable key for observed geometry.");
        Require(p.Detail > 0 && p.Evidence is { Length: > 0 and <= 128 }, path + "/evidence",
            "Observed parts require 1–128 distinct photo references. Omit evidence for inferred geometry.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < p.Evidence!.Length; i++)
        {
            var item = p.Evidence[i];
            var ptr = $"{path}/evidence/{i}";
            Require(item != null && Regex.IsMatch(item.View, @"\Av[1-9][0-9]{0,7}\z") && seen.Add(item.View),
                ptr + "/view", "Assign an anonymous, unique view such as v1.");
            Require(item!.ImageSize is null || (item.ImageSize.Length == 2 && item.ImageSize.All(n => n > 0 && n <= 1000000)),
                ptr + "/imageSize", "Use upright integer width and height in pixels.");
            var rect = item.Rect;
            Require(rect is { Length: 4 } && rect.All(d => d >= 0 && d <= 1) && rect[0] < rect[2] && rect[1] < rect[3],
                ptr + "/rect", "Use normalized left, top, right, bottom in the upright photo.");
            if(item.Outline is { } outline)
            {
                Require(outline.Length is >=3 and <=2048 && outline.All(x=>x is {Length:2} &&
                    x[0]>=rect[0] && x[0]<=rect[2] && x[1]>=rect[1] && x[1]<=rect[3]),ptr+"/outline",
                    "Use normalized [u,v] points inside the observed region.");
                double area=0;
                for(int j=0;j<outline.Length;j++){
                    var a=outline[j]; var b=outline[(j+1)%outline.Length];
                    area+=a[0]*b[1]-a[1]*b[0];
                }
                Require(Math.Abs(area)>1e-12,ptr+"/outline","Give the outline a non-zero area.");
            }
        }
    }

    static bool SameOutline(double[][]? a,double[][]? b) => a!=null && b!=null &&
        a.Length==b.Length && a.Zip(b).All(p=>p.First.SequenceEqual(p.Second));

    public static void Preserve(Part before, Part after, string path)
    {
        Require(after.Detail >= before.Detail, path + "/detail", "Cannot lower the detail of a recorded observation.", "detail_loss");
        if (before.Finish != null)
            Require(after.Finish != null, path + "/finish", "Retain the surface finish.", "detail_loss");
        if (before.Detail == 0) return;
        if (before.Ellipsoids != null)
            Require(after.Ellipsoids != null && after.Ellipsoids.Length >= before.Ellipsoids.Length,
                path + "/ellipsoids", "Keep observed curves.", "detail_loss");
        if (before.Surface != null)
            Require(after.Surface != null && after.Surface.Indices.Length >= before.Surface.Indices.Length,
                path + "/surface", "Keep previously observed geometry or submit a simplification for separate review.", "detail_loss");
        Require(before.Color == null || after.Color != null, path + "/color", "Keep the documented color.", "detail_loss");
        foreach (var old in before.Evidence!)
            Require(after.Evidence!.Any(x => x.View == old.View && x.Rect.SequenceEqual(old.Rect) &&
                    (old.ImageSize == null || x.ImageSize?.SequenceEqual(old.ImageSize) == true) &&
                    (old.Outline==null || SameOutline(old.Outline,x.Outline))),
                path + "/evidence", "Do not discard or relabel previous observations.", "evidence_conflict");
    }

    static Part Combine(Part before, Part after, string path)
    {
        var all = (before.Evidence ?? []).ToDictionary(x => x.View);
        int original = all.Count;
        bool traced=false;
        foreach (var observation in after.Evidence!)
        {
            if (!all.TryAdd(observation.View, observation))
            {
                var previous = all[observation.View];
                Require(previous.Rect.SequenceEqual(observation.Rect) && (previous.ImageSize == null ||
                    observation.ImageSize == null || previous.ImageSize.SequenceEqual(observation.ImageSize)), path + "/evidence",
                    "The same photo token has conflicting regions or dimensions for this part.", "evidence_conflict");
                Require(previous.Outline==null || observation.Outline==null || SameOutline(previous.Outline,observation.Outline),
                    path+"/evidence","Different tracing for the same view.","evidence_conflict");
                traced |= previous.Outline==null && observation.Outline!=null;
                all[observation.View]=previous with {ImageSize=previous.ImageSize??observation.ImageSize,Outline=previous.Outline??observation.Outline};
            }
        }
        var merged = after with { Evidence = all.Values.ToArray(), Color = after.Color ?? before.Color, Finish = after.Finish ?? before.Finish };
        Preserve(before, merged, path);
        Require(traced || all.Count > original || after.Detail > before.Detail, path + "/evidence",
            "Supply another view or increase detail for this observation.", "no_new_evidence");
        CheckEvidence(merged, path);
        return merged;
    }

    public static Recipe Apply(JsonElement request, JsonElement? separateModel = null) =>
        Propose(request, separateModel).Candidate;

    public static Proposal Propose(JsonElement request, JsonElement? separateModel = null, IReadOnlyDictionary<string,Recipe>? catalog = null, bool reviewOnly=false)
    {
        Require(request.ValueKind == JsonValueKind.Object, "", "Send a refinement request.");
        foreach (var field in request.EnumerateObject())
            Require(field.Name is "model" or "modelId" or "baseVersion" or "updates" or "additions" or "changes" or "captures" or "confirmations" or "corrections",
                "/" + field.Name.Replace("~","~0").Replace("/","~1"), "Unexpected refinement field.", "unexpected_field");
        Require(!separateModel.HasValue || !request.TryGetProperty("model", out _), "/model", "Supply the model exactly once.");

        foreach (var key in new[] { "modelId", "baseVersion" })
            Require(request.TryGetProperty(key, out _), "/" + key, "Missing refinement field.", "required");
        Recipe model;
        if (!separateModel.HasValue && !request.TryGetProperty("model",out _))
        {
            if(catalog==null) throw new RecipeError("required","/model","Supply a model file.");
            string? target=request.GetProperty("modelId").ValueKind==JsonValueKind.String?request.GetProperty("modelId").GetString():null;
            if(target==null||!catalog.TryGetValue(target,out model!)) throw new RecipeError("not_found","/modelId","Use a registered model ID.");
        }
        else
        {
            try { model = Recipe.Parse(separateModel ?? request.GetProperty("model")); }
            catch (RecipeError e) { throw new RecipeError(e.Code, "/model" + e.Pointer, e.Message); }
        }
        Require(model.Kind is "building" or "terrain", "/model/kind", "Select a terrain or building recipe.");
        var id = request.GetProperty("modelId");
        var revision = request.GetProperty("baseVersion");
        Require(id.ValueKind == JsonValueKind.String && id.GetString() == model.Id, "/modelId", "Target ID differs from the supplied model.", "revision_conflict");
        Require(revision.ValueKind == JsonValueKind.Number && revision.TryGetInt32(out int v) && v == model.Version && v < int.MaxValue,
            "/baseVersion", "Check the supplied model revision and retry against the latest copy.", "revision_conflict");
        var views = (model.Captures ?? []).ToDictionary(c=>c.View);
        var incoming = new HashSet<string>();
        if (request.TryGetProperty("captures",out var sources))
        {
            Require(sources.ValueKind == JsonValueKind.Array && sources.GetArrayLength() is >0 and <=8192,"/captures","Supply new capture metadata.");
            int n=0;
            foreach(var item in sources.EnumerateArray())
            {
                string path=$"/captures/{n++}";
                Require(item.ValueKind==JsonValueKind.Object,path,"Expected a capture object.");
                Recipe.CheckCaptureFields(item,path);
                Capture c;
                try { c=item.Deserialize<Capture>(Recipe.Options)!; }
                catch(JsonException){throw new RecipeError("invalid_recipe",path,"Unknown capture field or invalid value.");}
                Timeline.CheckCapture(c,path);
                Require(views.TryAdd(c.View,c),path+"/view","The view token already exists.","evidence_conflict");
                incoming.Add(c.View);
            }
        }
        if(model.Kind=="terrain")return Ground.Propose(model,request,views,incoming);
        Require(!request.TryGetProperty("corrections",out _),"/corrections","Select a terrain model to change the ground.","unexpected_field");
        var parts = model.Parts!.ToList();
        var keys = new Dictionary<string,int>();
        for (int i = 0; i < parts.Count; i++)
            if (parts[i].Key is string k) keys.Add(k, i);
        var touched = new HashSet<string>();
        bool repeated=false;
        var audit = new List<Edit>();
        var history = (model.History ?? []).ToList();
        Part ReadPart(JsonElement item,string path)
        {
            Require(item.ValueKind==JsonValueKind.Object,path,"Expected a part.");
            Recipe.CheckPartFields(item,path);
            Part p;
            try { p=item.Deserialize<Part>(Recipe.Options)!; }
            catch(JsonException){ throw new RecipeError("invalid_recipe",path,"Check part types and permitted fields."); }
            try { (model with { Parts = [p], History=null, Captures=null }).Check(); }
            catch (RecipeError e) { throw new RecipeError(e.Code, path + e.Pointer["/parts/0".Length..], e.Message); }
            return p;
        }
        // Apply one correction only to this observation frame. Dated changes
        // and historical geometry remain in their original reference frames.
        var observations=new List<Part>();
        foreach(string group in new[]{"updates","additions"})
        {
            if(!request.TryGetProperty(group,out var input))continue;
            Require(input.ValueKind==JsonValueKind.Array && input.GetArrayLength() is >=1 and <=8192,
                "/"+group,"Supply a non-empty list of parts.");
            int i=0;
            foreach(var el in input.EnumerateArray())observations.Add(ReadPart(el,$"/{group}/{i++}"));
        }
        var alignment=Registration.Align(parts,observations);
        if(!reviewOnly && alignment?.Conflicts.FirstOrDefault() is { } conflict)
        {
            string group=keys.ContainsKey(conflict.Incoming)?"updates":"additions";
            throw new RecipeError("alignment_conflict","/"+group,
                $"Review {conflict.Incoming} against {conflict.Existing}. Resolve or split the disputed observation before refinement.");
        }
        int observationIndex=0;
        foreach (string field in new[] { "updates", "additions", "changes", "confirmations" })
        {
            if (!request.TryGetProperty(field, out var changes)) continue;
            // Index after updates. A new label cannot turn a known surface into a second part.
            var shapes = field == "additions" ? Fusion.ShapeIndex(parts) : null;
            Require(changes.ValueKind == JsonValueKind.Array && changes.GetArrayLength() is >= 1 and <= 8192, "/" + field, "Supply a non-empty list of parts.");
            int n = 0;
            foreach (var item in changes.EnumerateArray())
            {
                var path = $"/{field}/{n++}";
                Require(item.ValueKind == JsonValueKind.Object, path, "Expected a replacement part.");
                if (field == "confirmations")
                {
                    Recipe.CheckPartFields(item,path);
                    Confirmation confirmation;
                    try { confirmation=item.Deserialize<Confirmation>(Recipe.Options)!; }
                    catch(JsonException){throw new RecipeError("invalid_recipe",path,"Use only key and evidence for confirmations.");}
                    Require(keys.TryGetValue(confirmation.Key, out int current),path+"/key","Unknown part key.","unknown_part");
                    Require(touched.Add(confirmation.Key),path+"/key","Supply one edit per part.");
                    var refs=confirmation.Evidence;
                    CheckEvidence(parts[current] with {Detail=1,Evidence=refs},path);
                    var batches=refs.GroupBy(o=>{
                        int period=-1;
                        foreach(var a in history.Select((state,i)=>(state,i)).Where(x=>x.state.Part.Key==confirmation.Key))
                            if(Timeline.Before(o,views,Timeline.Instant(a.state.Until,path),path)){period=a.i;break;}
                        return period;
                    }).ToArray();
                    foreach(var batch in batches)
                    {
                        int slot=batch.Key;
                        var existing=slot<0?parts[current]:history[slot].Part;
                        Require(existing.Detail>0,path+"/key","Submit an observed replacement for an inferred part.");
                        var supported=Combine(existing,existing with {Evidence=batch.ToArray()},path);
                        if(slot<0)parts[current]=supported;
                        else history[slot]=history[slot] with { Part=supported };
                        audit.Add(new Edit(field,existing,supported,slot<0?null:history[slot].Until));
                    }
                    continue;
                }
                Part part=field=="changes"?ReadPart(item,path):observations[observationIndex++];
                Require(part.Key != null && touched.Add(part.Key), path + "/key", "Supply one change per stable part key.");
                Require(part.Detail > 0, path + "/detail", "Photo refinement requires visible evidence.", "detail_loss");
                bool found = keys.TryGetValue(part.Key!, out int index);
                if (field == "updates")
                {
                    Require(found, path + "/key", "Unknown part. Use additions for new keys.", "unknown_part");
                    var old=parts[index];
                    parts[index] = Combine(old, part, path);
                    audit.Add(new Edit(field,old,parts[index],null));
                }
                else if(field=="changes")
                {
                    Require(found,path+"/key","Changes require a known part.","unknown_part");
                    var old=parts[index];
                    Require(old.Detail>0,path,"For inferred geometry use updates.");
                    var earliest=part.Evidence!.Min(o=>Timeline.Time(o,views,path));
                    Require(old.Evidence!.All(o=>Timeline.Before(o,views,earliest,path)),path+"/evidence",
                        "New appearance overlaps existing observations. Request review of the timeline.","time_conflict");
                    Require(!Edit.SameGeometry(old,part) || old.Color!=part.Color || old.Finish!=part.Finish,
                        path,"This is the same appearance. Submit a confirmation instead.","no_new_evidence");
                    var boundary=earliest.ToUniversalTime().ToString("O",System.Globalization.CultureInfo.InvariantCulture);
                    history.Add(new ArchivedPart(boundary,old));
                    parts[index]=part;
                    audit.Add(new Edit(field,old,part,boundary));
                }
                else
                {
                    Require(!found, path + "/key", "That part already exists. Use updates.", "duplicate_part");
                    string shape = Edit.Geometry(part);
                    if (!shapes!.TryAdd(shape, parts.Count))
                    {
                        int target = shapes[shape];
                        Require(target >= 0 && target < model.Parts!.Length, path,
                            "Ambiguous or repeated addition. Combine the evidence under one key.", "duplicate_part");
                        var old = parts[target];
                        Require(old.Key != null && !touched.Contains(old.Key) && !history.Any(h=>h.Part.Key==old.Key),
                            path, "Resolve the existing part and its timeline before confirming.", "duplicate_part");
                        Require((part.Color == null || old.Color == null || part.Color == old.Color) &&
                            (part.Finish == null || old.Finish == null || part.Finish == old.Finish),
                            path, $"Review the material change on {old.Key}.", "evidence_conflict");
                        Part fused;
                        try { fused = Combine(old,part with { Key=old.Key, Detail=Math.Max(old.Detail,part.Detail) },path); }
                        catch(RecipeError e) when(e.Code=="no_new_evidence" &&
                            (part.Color==null || part.Color==old.Color) && (part.Finish==null || part.Finish==old.Finish))
                        {
                            repeated=true;
                            continue;
                        }
                        touched.Add(old.Key!);
                        parts[target] = fused;
                        string op = fused.Detail==old.Detail && old.Finish==fused.Finish && old.Color==fused.Color
                            ? "confirmations" : "updates";
                        audit.Add(new Edit(op,old,fused,null));
                        continue;
                    }
                    parts.Add(part);
                    audit.Add(new Edit(field,null,part,null));
                }
            }
        }
        Require(!repeated || audit.Count>0,"/additions","These surfaces and observations are already recorded.","no_new_evidence");
        Require(touched.Count > 0, "", "Send updates, additions, confirmations or changes.");
        incoming.ExceptWith(audit.SelectMany(edit=>edit.After.Evidence!).Select(o=>o.View));
        Require(incoming.Count==0,"/captures","Connect every incoming capture to a changed part.");
        var next = model with { Version = model.Version + 1, Parts = parts.ToArray(),
            History=history.Count>0 ? history.ToArray() : null,
            Captures=views.Count>0 ? views.Values.ToArray() : null };
        next.Check();
        return new Proposal(model,next,audit.ToArray()){Alignment=alignment};
    }
}
