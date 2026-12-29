record Edit(string Operation, Part? Before, Part After, string? Boundary)
{
    public static string Geometry(Part p) => System.Text.Json.JsonSerializer.Serialize(
        new { p.Center, p.Size, p.Yaw, p.Surface, p.Ellipsoids });
    public static bool SameGeometry(Part a, Part b) =>
        a.Center == b.Center && a.Size == b.Size && a.Yaw == b.Yaw &&
        a.Surface == b.Surface && a.Ellipsoids == b.Ellipsoids || Geometry(a) == Geometry(b);
}
record Proposal(Recipe Original, Recipe Candidate, Edit[] Edits)
{
    // Summaries keep the full submitted geometry available for separate visual review.
    public Registration.Result? Alignment {get; init;}
    object Summary(Part part,Func<Part,int> count)
    {
        var single=Candidate with { Parts=[part], History=null, Captures=null };
        var mesh=Translation.Prepare(single);
        return new {
            part.Key, part.Detail, part.Color, part.Finish,
            evidence=part.Evidence ?? [],
            viewCount=part.Evidence?.Length??0,sourceCount=count(part),
            kind=part.Surface!=null?"surface":part.Ellipsoids!=null?"ellipsoids":"box",
            triangles=mesh.Faces,
            minEnu=new[]{mesh.Min.X,-mesh.Max.Z,mesh.Min.Y},
            maxEnu=new[]{mesh.Max.X,-mesh.Min.Z,mesh.Max.Y}
        };
    }
    public object Report(Mesh? prepared=null)
    {
        if(Candidate.Kind=="terrain")return GroundReview.Compare(Original,Candidate,prepared?.GroundField);
        var count=Candidate.SourceCounter();
        var used=Edits.SelectMany(e=>(e.Before?.Evidence??[]).Concat(e.After.Evidence??[])).Select(o=>o.View).ToHashSet();
        var captures=(Candidate.Captures??[]).Where(c=>used.Contains(c.View)).ToArray();
        return new {
            modelId=Candidate.Id, baseVersion=Original.Version, proposedVersion=Candidate.Version,
            reviewRequired=true, autoMerge=false, Candidate.Scope, Candidate.Lat, Candidate.Lon,
            alignment=Alignment,
            Candidate.Source, Candidate.SourceUrl, Candidate.License, unit="m",
            captures, missingCaptureTimes=used.Except(captures.Where(c=>c.CapturedAt!=null).Select(c=>c.View)).Order().ToArray(),
            edits=Edits.Select(e=>new {
                operation=e.Operation, key=e.After.Key, boundary=e.Boundary,
                previous=e.Before==null?null:Summary(e.Before,count), proposed=Summary(e.After,count),
                newViews=e.After.Evidence!.Select(o=>o.View).Except((e.Before?.Evidence??[]).Select(o=>o.View)).ToArray(),
                geometryChanged=e.Before==null || !Edit.SameGeometry(e.Before,e.After),
                materialChanged=e.Before==null || e.Before.Color!=e.After.Color || e.Before.Finish!=e.After.Finish
            }).ToArray()
        };
    }
}
