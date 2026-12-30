#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Nex.App;

// Visit a page with a passive canvas. It collects its own localized text, without
// issuing draws, opening a dialog or doing graphics work on the background thread.
internal sealed class MenuLabels
{
    private readonly List<(string Text,float Size,bool Fine)> items=new();
    private Task<Action>? pending;
    private float scale;
    private int step;
    internal void Add(string text,float size,bool fine)=>items.Add((text,size,fine));
    internal int Count=>items.Count;

    internal void Begin(OpsCanvas g,Action<OpsCanvas> layout)
    {
        items.Clear();
        layout(g with {Labels=this,Passive=true});
        pending=UiText.PrepareMasks(items);
    }

    internal bool Finish()
    {
        if(pending==null)return true;
        if(!pending.IsCompleted)return false;
        var ready=pending;
        pending=null;
        // A failed speculative layout must never prevent normal synchronous drawing.
        if(ready.IsCompletedSuccessfully)ready.Result();
        else if(ready.Exception is {} error)Console.Error.WriteLine(error.GetBaseException().Message);
        return true;
    }

    internal void Step(OpsCanvas g)
    {
        if(!Finish())return;
        if(scale!=g.S){scale=g.S;step=0;}
        if(step>=3)return;
        switch(step++)
        {
            case 0: Begin(g,MainMenuScene.CollectLab);break;
            case 1: Begin(g,CommandSettings.Draw);break;
            case 2: Begin(g,new KeyboardEditor(KeyBindings.Current).Draw);break;
        }
    }
}
#endif
