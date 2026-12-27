using System.Text.Json;
using System.Text.Encodings.Web;

// Earth v1 exterior study. Layout in metres. The view from above the stairs faces +Y.
// The angle and all dimensions are rough photographic estimates, not a ground survey.
const double lat=29.5552, lon=106.5698;
const double bearing=207.0;    // assumed azimuth of the downhill view
const double yaw0=360-bearing;
const double rad=Math.PI/180;
const string id="cn-cq-shibati-lantern-court";
const string evidence="https://gochina.com.tw/chongqing-shibati/";
var parts=new List<object>();
var plan=new List<object>();
var detail=new List<object>();
var groups=new Dictionary<string,List<int>>();
string group="01_Terrain";
void Group(string label){group=label;}
double Q(double d)=>Math.Round(d,4);
double[] Rotate(double x,double y,double angle)=>[x*Math.Cos(angle*rad)-y*Math.Sin(angle*rad),x*Math.Sin(angle*rad)+y*Math.Cos(angle*rad)];
void Box(double x,double y,double z,double w,double d,double h,string mat,double yaw=0,bool draw=true){
    var p=Rotate(x,y,yaw0);
    if(!groups.ContainsKey(group))groups.Add(group,new());
    groups[group].Add(parts.Count);
    parts.Add(new{center=new[]{Q(p[0]),Q(p[1]),Q(z)},size=new[]{Q(w),Q(d),Q(h)},yaw=Q((yaw0+yaw)%360)});
    if(draw)plan.Add(new{group,x,y,z,w,d,h,mat,yaw});
}
void Add(string type,params double[] a)=>detail.Add(new{group,type,a});
void Slab(double x,double y,double top,double w,double d,double bottom,string mat="basalt"){
    Box(x,y,(top+bottom)/2,w,d,top-bottom,mat);
}
void Roof(double x,double y,double z,double span,double run,double rise,double az=0){
    // The v1 translator supports boxes. A stepped roof keeps the correct silhouette in v1.
    for(int i=0;i<6;i++)
      Box(x,y,z+rise*(i+.5)/6,span*(1-(i+.45)/6),run,rise/6,"tile",az,false);
    Add("roof",x,y,z,span,run,rise,az);
}
void Row(string label,double x,double y,double floor,double w,double d,double tall,int stories,double az,int style){
    Group(label);
    double z=floor+tall;
    Box(x,y,(z-.32)/2,w,d,z+.32,style==1?"plaster":style==2?"umber":"brick",az);
    for(int j=1;j<stories;j++)Box(x,y,floor+tall*j/stories,w+.35,d+.33,.21,"stone",az);
    Box(x,y,z-.12,w+.44,d+.36,.3,"beam",az);
    Roof(x,y,z,d+1.18,w+1.12,Math.Min(2.52,d*.268),az+90);
    Add("facade",x,y,floor,w,d,tall,stories,az,style);
    // Serve the gable end too, with its own projected architectural features.
    Add("endwall",x,y,floor,w,d,tall,stories,az,style);
}
Slab(0,2,0,45,45,-1.55);
Slab(0,-8,1.44,45,10,-.08);
Slab(0,-19.25,4.50,45,2.5,-.15);
Slab(-14.05,-15.5,4.50,16.9,5.0,-.15);
Slab(14.05,-15.5,4.50,16.9,5.0,-.15);
for(int j=0;j<17;j++)Slab(0,-18.0+(j+.5)*5/17,4.50-.18*(j+1),11.2,5.0/17,1.04,"step");
for(int j=0;j<8;j++)Slab(0,-3+(j+.5)*3/8,1.44-.18*j,13.8,.375,-.08,"step");
Slab(0,10,.36,14,1.5,-.04,"stone");
Slab(0,9.03,.18,14,.54,-.02,"step");
Add("paving",0,4.40,0,14.1,8.8);
Add("paving",0,-8,1.44,14,10);
Add("paving",0,-19.25,4.5,44.8,2.5);
Add("paving",-15.0,10,0,14.7,27.9);
Add("paving",15.0,10,0,14.7,27.9);
Add("paving",14.72,-8.0,1.44,15.40,10.0);
Add("paving",-14.72,-8.0,1.44,15.40,10.0);
Add("paving",14.07,-15.50,4.5,16.75,5);
Add("paving",-14.07,-15.50,4.5,16.75,5);
Add("paving",0,21.97,0,15.2,4.74);
Group("02_Clock_hall");
Box(.35,14.75,3.98,13.3,9.6,7.96,"brick");
Box(.35,14.75,4.20,13.54,9.80,.24,"stone");
for(int a=-1;a<=1;a+=2)Roof(.35+a*3.325,14.75,7.95,7.02,10.4,1.93);
Box(.35,9.65,5.23,2.01,.97,9.74,"stone");
Box(.35,9.58,10.10,2.51,1.21,.21,"stoneLight");
Box(.35,9.46,9.91,2.30,1.15,.25,"stone");
Box(.35,9.05,8.90,1.89,.28,1.90,"ivory");
for(int i=0;i<7;i++)Box(.35+(i-3)*2.17,9.77,2.24,.33,.52,3.76,"stone");
Add("clock",.35,9.95,.36);
Row("03_West_arcade",-10.96,3.93,0,12.6,7.8,8.7,2,90,0);
Row("04_Brick_gateway",-10.78,-7.71,1.44,10.4,7.6,8.38,2,90,0);
Row("05_East_balconies",10.75,4.06,0,12.55,7.50,8.40,2,-90,1);
Row("06_Timber_shop",-15.54,-16.66,4.5,6.52,12.65,6.58,2,90,2);
Row("07_South_lane",-10.58,15.22,0,9,6.5,6.62,2,90,1);
Row("08_Tea_house",11.72,14.5,0,7.15,8.12,8.75,2,-90,0);
Row("09_Roofline_a",-18.52,9.85,0,7.06,6.87,7.32,2,0,1);
Row("10_Roofline_b",-18.62,18.97,0,6.45,7.61,9.24,3,0,2);
Row("11_Roofline_c",18.9,5.78,0,5.23,9.66,6.62,2,0,0);
Row("12_Roofline_d",19.36,16.83,0,4.74,8.54,6.86,2,0,2);
Group("13_Chimneys");
foreach(var (x,y,z) in new[]{(-10.78,-7.6,11.4),(-10.96,5.4,10.8),(10.75,6.4,10.6),(-18.52,10,9.2)}){
    Box(x,y,z,1.48,1.20,2.34,"brick");
    Box(x,y,z+1.18,1.65,1.30,.22,"stoneLight");
    Box(x,y,z+1.75,1.32,1.05,.94,"plaster");
    Roof(x,y,z+2.22,1.94,1.47,.51);
    Add("vent",x,y,z+1.75);
}
Group("14_Cliff");
for(int j=0;j<7;j++)Box(16.72+.48*Math.Sin(j),-8.08,1.94+j*.98,10.7,9.62,.98,"rock",0,false);
Box(11.04,-8.35,3.09,.57,5.25,3.35,"stone",0,false);
Add("cliff",11.6,-8.10,1.44,10.6,9.85,7.1);
Group("15_Cliff_gallery");
Box(16.94,-8.07,8.60,10.62,9.97,.46,"beam");
Box(18.47,-8.07,10.45,7.0,9.77,3.67,"plaster");
for(int j=0;j<=6;j++)
    Box(11.74,-12.67+j*1.54,10.44,.29,.29,3.63,"beam");
Roof(16.80,-8.07,12.19,11.86,11.26,2.35);
Add("gallery",11.74,-12.67,8.83,9.24);
Group("16_Market_kiosks");
for(int j=-1;j<=1;j++){
    var x=.32+j*2.66;
    Box(x,-9.2,1.94,2.48,1.60,1.0,j<0?"amber":"red");
    Box(x,-9.2,3.87,2.61,2.19,.20,"awning",0,false);
    for(int i=-1;i<=1;i+=2)Box(x+1.13*i,-9.9,3.04,.076,.07,1.76,"umber");
    Add("stall",x,-9.2,1.44,j);
}
Group("17_Sign_and_lanterns");
Box(-5.45,-1.93,6.63,1.28,.32,4.80,"ink");
Add("sign",-5.45,-1.93,6.63);
// Catenary-inspired sag and the lantern grid across the stone court.
for(int row=0;row<10;row++){
    double y=-.25+row*.93;
    double z=5.31+.34*Math.Cos(row*.64);
    Add("lanterns",.15,y,z,6.68,12,row);
    for(int j=0;j<12;j++){
      double t=(j+.5)/12;
      Box(.15+(t-.5)*13.36,y,z-.50-.64*4*t*(1-t),.44,.44,.43,"red",0,false);
    }
}
Group("18_Planting");
foreach(var (x,y,z,height,wide) in new[]{(4.12,-5.71,1.44,5.56,2.56),(-5.33,19.92,0.0,8.8,3.16),(-17.5,-2.7,0.0,10.9,3.65),(17.42,-1.3,0.0,8.8,3.18),(17.58,21.58,0.0,9.3,3.54),(9.33,20.37,0.0,7.8,2.74),(-7.56,-17.03,4.5,6.4,2.28)}){
    Add("tree",x,y,z,height,wide);
}
Group("19_Rails_and_trims");
Add("rails",0);
Group("20_Street_details");
Add("street",0);
var opts=new JsonSerializerOptions{WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
var model=new{id,version=1,title="충칭 스바티 등롱 광장 일대 · 외관 습작",title_en="Chongqing Shibati lantern court exterior study",kind="building",scope="exterior",unit="m",lat,lon,
 source="Contributor-authorized exterior observations and public district descriptions. All dimensions, heights, orientation and building placements estimated. Anchor marks the vicinity only.",
 sourceUrl=evidence,license="LicenseRef-Earth-No-Claude-Training-1.0 (see LICENSE).",parts};
File.WriteAllText("shibati.json",JsonSerializer.Serialize(model,opts)+"\n");
File.WriteAllText("assembly.json",JsonSerializer.Serialize(new{version=1,lat,lon,bearing,yaw=yaw0,groups,plan,detail},opts)+"\n");
Console.WriteLine($"{parts.Count} v1 blocks, {detail.Count} procedural assemblies");
