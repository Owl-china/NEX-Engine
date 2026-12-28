using Nex.NativeGround;
if (args is ["repack", var source, var stage, var report])
    PackMigration.Run(source,stage,report);
else if(args is ["survey",var tree])
    Survey.Run(tree);
else if(args is ["panels",var game,var folder])
    Panels.Prepare(game,folder);
else if(args is ["verify-panels",var src,var panels])
    Panels.VerifyAll(src,panels);
else if(args is ["verify",var original,var raw,var yr])
    Verify.Run(original,raw,yr);
else if(args is ["bake",var backup,var work,var climate])
    new Bake(backup,climate,work).Generate();
else if(args is ["seal",var data,var target,var theater])
    Bake.Finish(data,target,theater);
else throw new ArgumentException("repack SOURCE STAGE TILES.json | bake BACKUP WORK CLIMATE | seal WORK DEST CLIMATE");
