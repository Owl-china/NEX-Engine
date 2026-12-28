using WeatherCatalog;

// 从项目根目录运行。默认检查，不直接修改规则、启动游戏或保存地图。
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
Console.OutputEncoding=new UTF8Encoding(false);
const string usage="dotnet run -c Beta --project tools/WeatherCatalog -- [--check [目录] | --out [目录] | --preview 改动.json | --self-test]";
try
{
    if(args.Length>2 || args.Length==2 && args[0] is not ("--check" or "--out" or "--preview") ||
        args.Length==1 && args[0] is not ("--check" or "--out" or "--self-test" or "--help"))
        throw new InvalidDataException(usage);
    if(args.FirstOrDefault()=="--help"){Console.WriteLine(usage);return 0;}
    string mode=args.FirstOrDefault()??"--check";
    var root=new DirectoryInfo(Directory.GetCurrentDirectory());
    while(root!=null && !File.Exists(Path.Combine(root.FullName,Settings.FieldFile)))root=root.Parent;
    if(root==null)throw new InvalidDataException("请在 NEX Engine 项目目录下执行。");
    Directory.SetCurrentDirectory(root.FullName);
    string? path=args.Length>1?Path.GetFullPath(args[1]):null;
    var inputs=new Inputs();
    var catalog=new Settings(inputs);
    catalog.Build();
    Related.Add(inputs,catalog.Items);
    Validation.SelfTest(inputs,catalog.Items);
    if(mode=="--preview")
    {
        var edits=Validation.Preview(inputs,catalog.Items,File.ReadAllText(path!));
        inputs.CheckSource();
        Console.WriteLine(JsonSerializer.Serialize(new{version=1,dryRun=true,edits},Export.Json));
        return 0;
    }
    var data=Export.Generate(inputs,catalog.Items);
    inputs.CheckSource();
    if(mode=="--self-test")
    {
        Validation.CheckPanel(data);
        int tested=Validation.ExerciseAll(inputs,catalog.Items);
        inputs.CheckSource();
        Console.WriteLine($"离线读取、范围探测和 {tested} 项模拟改值回读通过。");
        return 0;
    }
    return Export.Publish(path??Export.Output,data,mode=="--check");
}
catch(Exception ex)
{
    Console.Error.WriteLine("WeatherCatalog "+ex.GetBaseException().Message);
    return 1;
}
