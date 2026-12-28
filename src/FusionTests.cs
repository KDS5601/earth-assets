using System.Text.Json;
using System.Text.Json.Nodes;

static class FusionTests
{
    public static void Run()
    {
        static void Verify(bool ok) { if(!ok)throw new Exception("Fusion invariant failed."); }
        static void Reject(Action check)
        {
            try { check(); } catch(InvalidDataException) { return; }
            throw new Exception("Duplicate geometry passed.");
        }
        var first=new Part([0,0,1],[2,1,2],Key:"shop",Detail:1,
            Evidence:[new("v1",[0,.1,.8,.9])],Color:"#776655");
        var model=new Recipe("front","building",1,"Facade","m","Synthetic","https://example.org/test",
            "Synthetic",37,126,Scope:"exterior",Parts:[first]);
        var alias=first with {Key="other", Evidence=[new("v2",[0,0,1,1])]};
        Proposal Add(Part part)=>Refinement.Propose(JsonSerializer.SerializeToElement(
            new {modelId=model.Id,baseVersion=1,model,additions=new[]{part}},Recipe.Options));
        var merged=Add(alias);
        var p=merged.Candidate.Parts!.Single();
        Verify(p.Key=="shop" && p.Evidence!.Length==2 && merged.Edits.Single().Operation=="confirmations");
        Verify(merged.Candidate.Version==2 && first.Evidence!.Length==1);
        Verify(Add(alias with {Center=[0,0,4]}).Candidate.Parts!.Length==2);
        var mixed=Refinement.Propose(JsonSerializer.SerializeToElement(new {modelId=model.Id,baseVersion=1,model,
            additions=new[]{first with {Key="repeat"},alias with {Center=[0,0,4]}}},Recipe.Options));
        Verify(mixed.Candidate.Parts!.Length==2 && mixed.Edits.Single().Operation=="additions");
        foreach(var (part,code) in new[]{(alias with {Color="#aaaaaa"},"evidence_conflict"),
            (first with {Key="copy"},"no_new_evidence")})
        {
            try { Add(part);throw new Exception("Conflict was not detected."); }
            catch(RecipeError e) when(e.Code==code) { }
        }
        var copies=model with {Parts=[first,alias]};
        Reject(()=>Fusion.CheckParts(copies,null));
        Fusion.CheckParts(copies,JsonSerializer.SerializeToNode(copies,Recipe.Options)!.AsObject());
        Reject(()=>Fusion.CheckBuildings(model,model with {Id="copy",Parts=[alias]},[]));
        var control=new GroundControl("sample",[1,2],6,1,"survey",DeltaM:0,
            ObservedAt:"2026-01-01T12:00:00Z",SourceUrl:"https://example.org/survey");
        var land=model with {Kind="terrain",Scope=null,Parts=null,Km=.1,Corrections=[control]};
        var nearby=land with {Id="patch"};
        Reject(()=>Fusion.CheckGround(land,nearby,[]));
        Reject(()=>Fusion.CheckGround(land,nearby with {Corrections=[control with {Key="another",Center=[2,3]},control]},[]));
        var overlap=new List<string>();
        Fusion.CheckGround(land,nearby with {Corrections=[control with {Center=[4,3]}]},overlap);
        Verify(overlap.Count==1);

        var road=model with {Id="street",Kind="road",Parts=null,Scope=null,Width=6,Points=[[0,0,0],[30,0,0]]};
        var branch=road with {Id="other"};
        int Warnings(Recipe other)
        {
            var notes=new List<string>();
            Fusion.CheckRoads(road,other,notes);
            return notes.Count;
        }
        Reject(()=>Warnings(branch with {Points=[[30,0,0],[0,0,0]]}));
        Verify(Warnings(branch with {Points=[[30,0,0],[40,0,0]]})==0);
        Verify(Warnings(branch with {Points=[[15,-15,0],[15,15,0]]})==0);
        Verify(Warnings(branch with {Points=[[0,4,0],[30,4,0]]})==0);
        Verify(Warnings(branch with {Points=[[40,.1,0],[18,.2,0],[0,0,0]]})==1);
        Verify(Warnings(branch with {Points=[[30,0,6],[0,0,6]]})==1);
        Relief.offset(37,126,22,0,out double y,out double x);
        Verify(Warnings(branch with {Lat=y,Lon=x,Points=[[0,0,0],[-20,0,0]]})==1);
        Console.WriteLine("OK stable part fusion, conflicting evidence, repeated spans and road junctions");
    }
}
