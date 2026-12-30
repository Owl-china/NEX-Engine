#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Nex.App;

// A null-renderer canvas can collect the current, localized labels without opening
// a dialog or allocating its GPU resources. Reuse the ordinary text cache on idle frames.
internal sealed class MenuLabels
{
    private readonly Queue<(string Text,float Size,bool Fine)> queue=new();
    private float scale;
    private int step;
    internal void Add(string text,float size,bool fine)=>queue.Enqueue((text,size,fine));

    internal void Step(OpsCanvas g)
    {
        if(scale!=g.S){scale=g.S;step=0;queue.Clear();}
        if(queue.Count==0)
        {
            if(step>=3)return;
            var layout=g with {Labels=this,Passive=true};
            switch(step++)
            {
                case 0:
                    // Prepare the font sizes shared by both mission browsers.
                    foreach(int size in new[]{13,14,15,16,17,18,19,21,27,32})
                    {
                        Add("",size*scale,true);
                        Add("",size*scale,false);
                    }
                    break;
                case 1: CommandSettings.Draw(layout);break;
                case 2: new KeyboardEditor(KeyBindings.Current).Draw(layout);break;
            }
            return;
        }
        long begin=Stopwatch.GetTimestamp();
        while(queue.TryDequeue(out var item))
        {
            if(item.Text.Length==0)UiText.Prime(item.Size,item.Fine);
            else UiText.Measure(item.Text,item.Size,item.Fine);
            if(Stopwatch.GetElapsedTime(begin).TotalMilliseconds>=1)break;
        }
    }
}
#endif
