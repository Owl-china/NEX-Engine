using WeatherCatalog;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var inputs=new Inputs();
var empty=new Readers.Snapshot();
var current=new Readers.Snapshot(inputs.Local,inputs.Merged);
Console.WriteLine("Game "+Readers.Game+" "+Readers.Types.Length);
foreach(var t in Readers.Types){
 var p=WeatherEvents.Find(t);
 if(p!=null)Console.WriteLine($"{t} {p.Weight} {p.Preview} {p.Impact.HelicopterRecoveryChance}");
}
Console.WriteLine(Readers.Static(Readers.Game,"WeatherLabButtons"));
Console.WriteLine(Readers.Call(Readers.Game,"ParseWeather","Hail"));
Console.WriteLine(current.Get("InlandWater","Highlights"));
Console.WriteLine(current.Get("AlliedRadar","Rain"));
Console.WriteLine(current.Get("Weather.Weight.Infantry","nxredfox"));
Console.WriteLine(current.Get("Weather.Weight.Vehicle","shad"));
